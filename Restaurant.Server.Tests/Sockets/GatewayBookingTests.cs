using Microsoft.EntityFrameworkCore;
using Restaurant.Domain;
using Restaurant.Gateway.V1;
using Restaurant.Server.Sync;

namespace Restaurant.Server.Tests.Sockets;

public sealed class GatewayBookingTests
{
    private static async Task<(FakeGateway Gateway, SyncSocketSut Sut)> StartAsync()
    {
        var gateway = new FakeGateway();
        await gateway.StartAsync();
        var sut = new SyncSocketSut(gateway);
        await sut.StartAsync();
        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));
        return (gateway, sut);
    }

    private static string Rid() => Guid.NewGuid().ToString("N");

    private static Task<Frame> WaitBusinessAsync(FakeGateway gateway, string requestId)
        => gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.BusinessResponse
                && f.BusinessResponse.RequestId == requestId,
            TimeSpan.FromSeconds(15));

    private static PlaceReservation PlaceReservationFrame(
        SyncSocketSut sut, string requestId, Guid operationId, string tableNumber, DateTime startsAt, int minutes = 90)
        => new()
        {
            RequestId = requestId,
            PointId = sut.PointId.ToString(),
            IdempotencyKey = operationId.ToString(),
            Reservation = ProtoJson.ToStruct(new
            {
                operation_id = operationId,
                table_number = tableNumber,
                starts_at = startsAt.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                duration_minutes = minutes,
                guest_name = "Петров",
                guest_count = 2
            })
        };

    // PlaceReservation (сайт бронирует стол)

    [Fact]
    public async Task PlaceReservation_CreatesConfirmedReservation_AndPushesTableAndReservationFrames()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var startsAt = DateTime.UtcNow.AddHours(3);
        var operationId = Guid.NewGuid();
        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            PlaceReservation = PlaceReservationFrame(sut, rid, operationId, "5", startsAt)
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.True(br.Success);
        Assert.Equal("place_reservation", br.Operation);

        var reservationId = Guid.Parse(br.Payload.Fields["reservation_id"].StringValue);
        using (var db = sut.NewDbContext())
        {
            var r = await db.TableReservations.AsNoTracking()
                .SingleAsync(x => x.TableReservationId == reservationId);
            Assert.Equal(ReservationStatus.Confirmed, r.Status);
            Assert.Equal(operationId, r.OperationId);
            Assert.Equal("Петров", r.GuestName);
            Assert.Equal(2, r.GuestCount);
            Assert.Equal(TestIds.Table5, r.RestaurantTableId);
        }

        // Пуш 1: сайт узнаёт о статусе брони (создана -> confirmed).
        var resFrame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.ReservationStatusChanged
                && f.ReservationStatusChanged.ReservationId == reservationId.ToString(),
            TimeSpan.FromSeconds(15));
        var rsc = resFrame.ReservationStatusChanged;
        Assert.Equal("", rsc.OldStatus);
        Assert.Equal("confirmed", rsc.NewStatus);
        Assert.Equal("5", rsc.TableNumber);
        Assert.Equal(sut.PointId.ToString(), rsc.PointId);
        Assert.True(Guid.TryParse(rsc.EventId, out _));
        Assert.True(rsc.AtUnixMs > 0);

        // Пуш 2: карта стола на сайте. Зеркало семантики BookingController: событие состояния
        // стола шлётся всегда, но ACTIVE-бронь считается на момент now — бронь на будущее
        // не делает стол занятым сейчас (см. комментарий в Reserve). Гость отслеживает свою
        // бронь по ReservationStatusChanged выше; занятость на окно — через GetTablesAvailability.
        var tableFrame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.TableStatusChanged
                && f.TableStatusChanged.TableNumber == "5",
            TimeSpan.FromSeconds(15));
        var tsc = tableFrame.TableStatusChanged;
        Assert.Equal("free", tsc.Occupancy);
        Assert.Equal("", tsc.ActiveReservationId);
        Assert.Equal(sut.PointId.ToString(), tsc.PointId);

        // Локальная доска (BookingHub) тоже получила событие; outbox-дубль для облака —
        // ПОЛНАЯ схема контракта booking-service (reservation_id + new_status обязательны;
        // раньше уходила таблица-стола и booking молча отбрасывал событие).
        Assert.Single(sut.BookingClient.StatusChanged);
        Assert.Contains(sut.OutboxRows(), r => r.Type == "reservation.status_changed"
            && r.DataJson.Contains($"\"reservation_id\":\"{reservationId}\"")
            && r.DataJson.Contains("\"new_status\":\"confirmed\""));
        // Событие стола — отдельным типом table.status_changed (его booking игнорирует осознанно).
        Assert.Contains(sut.OutboxRows(), r => r.Type == "table.status_changed");
    }

    [Fact]
    public async Task PlaceReservation_SameOperationId_IsIdempotent()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var startsAt = DateTime.UtcNow.AddHours(4);
        var operationId = Guid.NewGuid();

        var rid1 = Rid();
        await gateway.SendFrameAsync(new Frame { PlaceReservation = PlaceReservationFrame(sut, rid1, operationId, "5", startsAt) });
        var first = (await WaitBusinessAsync(gateway, rid1)).BusinessResponse;
        Assert.True(first.Success);

        var rid2 = Rid();
        await gateway.SendFrameAsync(new Frame { PlaceReservation = PlaceReservationFrame(sut, rid2, operationId, "5", startsAt) });
        var second = (await WaitBusinessAsync(gateway, rid2)).BusinessResponse;
        Assert.True(second.Success);

        Assert.Equal(
            first.Payload.Fields["reservation_id"].StringValue,
            second.Payload.Fields["reservation_id"].StringValue);

        using (var db = sut.NewDbContext())
            Assert.Equal(1, await db.TableReservations.AsNoTracking().CountAsync(r => r.OperationId == operationId));

        // Локальное событие стола — ровно одно (идемпотентный прогон не нотифицирует).
        Assert.Single(sut.BookingClient.StatusChanged);
    }

    [Fact]
    public async Task PlaceReservation_OverlappingWindow_RespondsConflict()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var startsAt = DateTime.UtcNow.AddHours(3);
        sut.SeedReservation(startsAt, 90);   // уже занят стол 5 на [startsAt, +90мин)

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            PlaceReservation = PlaceReservationFrame(sut, rid, Guid.NewGuid(), "5", startsAt.AddMinutes(30))
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("conflict", br.ErrorCode);
        Assert.Contains("reserved", br.Message);
    }

    [Fact]
    public async Task PlaceReservation_UnknownTable_RespondsNotFound()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            PlaceReservation = PlaceReservationFrame(sut, rid, Guid.NewGuid(), "999", DateTime.UtcNow.AddHours(3))
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("not_found", br.ErrorCode);
    }

    [Fact]
    public async Task PlaceReservation_GuestCountOverCapacity_RespondsBadRequest()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var operationId = Guid.NewGuid();
        var frame = PlaceReservationFrame(sut, Rid(), operationId, "5", DateTime.UtcNow.AddHours(3));
        // стол 5 вмещает 4 — просим 10 гостей.
        frame.Reservation = ProtoJson.ToStruct(new
        {
            operation_id = operationId,
            table_number = "5",
            starts_at = DateTime.UtcNow.AddHours(3).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            duration_minutes = 90,
            guest_name = "Иванов",
            guest_count = 10
        });
        var rid = Rid();
        frame.RequestId = rid;
        await gateway.SendFrameAsync(new Frame { PlaceReservation = frame });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("bad_request", br.ErrorCode);
        Assert.Contains("capacity", br.Message);
    }

    // CancelReservation (гость отменяет с сайта)

    [Fact]
    public async Task CancelReservation_MarksCancelled_PushesFrames_AndFreesTable()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var reservationId = sut.SeedReservation(DateTime.UtcNow.AddHours(3));

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            CancelReservation = new CancelReservation
            {
                RequestId = rid,
                ReservationId = reservationId.ToString(),
                Reason = "планы изменились",
                PointId = sut.PointId.ToString()
            }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.True(br.Success);
        Assert.Equal("cancel_reservation", br.Operation);
        Assert.Equal("Cancelled", br.Payload.Fields["status"].StringValue);
        Assert.Equal("планы изменились", br.Payload.Fields["cancel_reason"].StringValue);

        using (var db = sut.NewDbContext())
        {
            var r = await db.TableReservations.AsNoTracking().SingleAsync(x => x.TableReservationId == reservationId);
            Assert.Equal(ReservationStatus.Cancelled, r.Status);
            Assert.Equal("планы изменились", r.CancelReason);
            Assert.NotNull(r.EndedAt);
        }

        // Пуш 1: статус брони (confirmed -> cancelled) с причиной.
        var resFrame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.ReservationStatusChanged
                && f.ReservationStatusChanged.ReservationId == reservationId.ToString(),
            TimeSpan.FromSeconds(15));
        Assert.Equal("confirmed", resFrame.ReservationStatusChanged.OldStatus);
        Assert.Equal("cancelled", resFrame.ReservationStatusChanged.NewStatus);
        Assert.Equal("планы изменились", resFrame.ReservationStatusChanged.Reason);

        // Пуш 2: стол освободился.
        var tableFrame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.TableStatusChanged
                && f.TableStatusChanged.TableNumber == "5",
            TimeSpan.FromSeconds(15));
        Assert.Equal("free", tableFrame.TableStatusChanged.Occupancy);
        Assert.Equal("", tableFrame.TableStatusChanged.ActiveReservationId);

        Assert.Single(sut.BookingClient.StatusChanged);
        Assert.Contains(sut.OutboxRows(), r => r.Type == "reservation.status_changed"
            && r.DataJson.Contains($"\"reservation_id\":\"{reservationId}\"")
            && r.DataJson.Contains("\"new_status\":\"cancelled\"")
            && r.DataJson.Contains("\"reason\":\"планы изменились\""));
        Assert.Contains(sut.OutboxRows(), r => r.Type == "table.status_changed");
    }

    [Fact]
    public async Task CancelReservation_Retry_IsIdempotent()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var reservationId = sut.SeedReservation(DateTime.UtcNow.AddHours(3));

        var rid1 = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            CancelReservation = new CancelReservation { RequestId = rid1, ReservationId = reservationId.ToString() }
        });
        var first = (await WaitBusinessAsync(gateway, rid1)).BusinessResponse;
        Assert.True(first.Success);

        // Ретрай шлюза после успешной отмены: успех (а не 409), состояние то же.
        var rid2 = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            CancelReservation = new CancelReservation { RequestId = rid2, ReservationId = reservationId.ToString() }
        });
        var second = (await WaitBusinessAsync(gateway, rid2)).BusinessResponse;
        Assert.True(second.Success);
        Assert.Equal(
            first.Payload.Fields["reservation_id"].StringValue,
            second.Payload.Fields["reservation_id"].StringValue);

        // Локальное событие стола — одно (повтор не нотифицирует).
        Assert.Single(sut.BookingClient.StatusChanged);
    }

    [Fact]
    public async Task CancelReservation_NoShow_RespondsConflict()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var reservationId = sut.SeedReservation(DateTime.UtcNow.AddHours(3), status: ReservationStatus.NoShow);

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            CancelReservation = new CancelReservation { RequestId = rid, ReservationId = reservationId.ToString() }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("conflict", br.ErrorCode);
    }

    [Fact]
    public async Task CancelReservation_BadGuid_RespondsBadRequest()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            CancelReservation = new CancelReservation { RequestId = rid, ReservationId = "not-a-guid" }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("bad_request", br.ErrorCode);
    }

    [Fact]
    public async Task CancelReservation_Unknown_RespondsNotFound()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            CancelReservation = new CancelReservation { RequestId = rid, ReservationId = Guid.NewGuid().ToString() }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("not_found", br.ErrorCode);
    }
}
