using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Domain;
using Restaurant.Server.Controllers;
using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Server.Tests;

public static class BookingTestIds
{
    public static readonly Guid Table1 = Guid.Parse("10000000-0000-4000-8000-000000000001"); // cap 2
    public static readonly Guid Table2 = Guid.Parse("20000000-0000-4000-8000-000000000002"); // cap 4
    public static readonly Guid Table3 = Guid.Parse("30000000-0000-4000-8000-000000000003"); // cap 6
}

/// <summary>
/// System-Under-Test для booking-сервиса: свежая SQLite-БД (<see cref="SqliteTestDb"/>, реальная
/// AppDbContext поверх :memory:) + recording-нотификатор хаба столов + BookingController. Дополнительно
/// сеем столы Table1/2/3 (Table5 уже в SeedReference). Брони для сценария сеем напрямую в throwaway-
/// контексте (см. <see cref="SeedReservation"/>), контроллер работает со свежим трекером — как в Sut
/// для заказов. Notifier-шпион (<see cref="FakeBookingHubClient"/>) позволяет тестам проверять, что
/// после Reserve/Cancel/SetStatus/CreateTable/DeleteTable/UpdateCapacity пушится нужное событие хаба.
/// </summary>
public sealed class BookingSut : IDisposable
{
    public SqliteTestDb Db { get; }
    public FakeBookingHubClient Client { get; }
    public RecordingBookingNotifier Notifier { get; }
    public BookingController Controller { get; }

    public BookingSut()
    {
        Db = new SqliteTestDb();
        using (var seed = Db.NewSeedContext())
        {
            seed.RestaurantTables.AddRange(
                new RestaurantTable { RestaurantTableId = BookingTestIds.Table1, Number = "1", Capacity = 2 },
                new RestaurantTable { RestaurantTableId = BookingTestIds.Table2, Number = "2", Capacity = 4 },
                new RestaurantTable { RestaurantTableId = BookingTestIds.Table3, Number = "3", Capacity = 6 });
            seed.SaveChanges();
        }
        Client = new FakeBookingHubClient();
        Notifier = new RecordingBookingNotifier(Client);
        Controller = new BookingController(Db.Db, Notifier);
    }

    public void Dispose() => Db.Dispose();

    /// <summary>Засеять бронь напрямую — для тестов cancel/seat/overlap/state (минуя валидацию контроллера).</summary>
    public TableReservation SeedReservation(
        Guid tableId, DateTime startsAt, int durationMinutes,
        ReservationStatus status = ReservationStatus.Confirmed,
        string? guestName = null, int? guestCount = null,
        Guid? operationId = null)
    {
        var now = DateTime.UtcNow;
        var r = new TableReservation
        {
            TableReservationId = Guid.CreateVersion7(),
            RestaurantTableId = tableId,
            StartsAt = startsAt,
            EndsAt = startsAt.AddMinutes(durationMinutes),
            DurationMinutes = durationMinutes,
            Status = status,
            GuestName = guestName,
            GuestCount = guestCount,
            OperationId = operationId ?? Guid.CreateVersion7(),
            CreatedAt = now,
            UpdatedAt = now,
        };
        using (var seed = Db.NewSeedContext())
        {
            seed.TableReservations.Add(r);
            seed.SaveChanges();
        }
        return r;
    }
}

public class BookingTests
{
    //------- Reserve-------

    [Fact]
    public async Task Reserve_HappyPath_Returns201_Confirmed()
    {
        using var sut = new BookingSut();
        var start = DateTime.UtcNow.AddMinutes(30);
        var req = new CreateReservationRequest(Guid.NewGuid(), start, 90, GuestName: "Иванов", GuestCount: 2);

        var result = await sut.Controller.Reserve("1", req, default);

        Assert.Equal(201, result.Status());
        var dto = result.Get<TableReservationDto>();
        Assert.Equal(ReservationStatus.Confirmed, dto.Status);
        Assert.Equal("1", dto.TableNumber);
        Assert.Equal(2, dto.TableCapacity);
        Assert.Equal(90, dto.DurationMinutes);
        Assert.Equal(dto.StartsAt.AddMinutes(90), dto.EndsAt);
        Assert.Equal("Иванов", dto.GuestName);
        Assert.Equal(2, dto.GuestCount);
    }

    [Fact]
    public async Task Reserve_BelowMinDuration_Returns400()
    {
        using var sut = new BookingSut();
        var req = new CreateReservationRequest(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(30), 30); // 30min < 1h
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task Reserve_AboveMaxDuration_Returns400()
    {
        using var sut = new BookingSut();
        var req = new CreateReservationRequest(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(30), 750); // 12.5h > MaxReservationHours(12)
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task Reserve_FiveHours_WithinOneToTwelveRange_Returns201()
    {
        // 5h — валидная длительность по контракту точки (Min=1ч, Max=12ч; комментарий
        // старого теста предполагал максимум 4ч — устаревшая константа).
        using var sut = new BookingSut();
        var req = new CreateReservationRequest(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(30), 300);
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(201, result.Status());
    }

    [Fact]
    public async Task Reserve_MinDurationBoundary_Returns201()
    {
        using var sut = new BookingSut();
        var req = new CreateReservationRequest(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(30), 60); // ровно 1h
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(201, result.Status());
    }

    [Fact]
    public async Task Reserve_PastStart_Returns400()
    {
        using var sut = new BookingSut();
        var req = new CreateReservationRequest(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(-5), 90);
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task Reserve_Overlap_Returns409()
    {
        using var sut = new BookingSut();
        var start = DateTime.UtcNow.AddMinutes(30);
        sut.SeedReservation(BookingTestIds.Table1, start, 90);                // [start, start+90)
        var req = new CreateReservationRequest(Guid.NewGuid(), start.AddMinutes(30), 60); // overlaps
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(409, result.Status());
    }

    [Fact]
    public async Task Reserve_AdjacentWindow_NoOverlap_Returns201()
    {
        using var sut = new BookingSut();
        var start = DateTime.UtcNow.AddMinutes(30);
        sut.SeedReservation(BookingTestIds.Table1, start, 90);                // [start, start+90)
        var req = new CreateReservationRequest(Guid.NewGuid(), start.AddMinutes(90), 60); // starts at existing.EndsAt
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(201, result.Status());
    }

    [Fact]
    public async Task Reserve_Idempotent_RepeatReturns200_SameId_NoDuplicate()
    {
        using var sut = new BookingSut();
        var opId = Guid.NewGuid();
        var req = new CreateReservationRequest(opId, DateTime.UtcNow.AddMinutes(30), 90);

        var first = await sut.Controller.Reserve("1", req, default);
        var second = await sut.Controller.Reserve("1", req, default);

        Assert.Equal(201, first.Status());
        Assert.Equal(200, second.Status());
        Assert.Equal(first.Get<TableReservationDto>().ReservationId, second.Get<TableReservationDto>().ReservationId);

        var list = await sut.Controller.ListReservations("1", null, null, default);
        Assert.Single(list.Get<IReadOnlyList<TableReservationDto>>());
    }

    [Fact]
    public async Task Reserve_TableNotFound_Returns404()
    {
        using var sut = new BookingSut();
        var req = new CreateReservationRequest(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(30), 90);
        var result = await sut.Controller.Reserve("999", req, default);
        Assert.Equal(404, result.Status());
    }

    [Fact]
    public async Task Reserve_EmptyOperationId_Returns400()
    {
        using var sut = new BookingSut();
        var req = new CreateReservationRequest(Guid.Empty, DateTime.UtcNow.AddMinutes(30), 90);
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task Reserve_GuestCountExceedsCapacity_Returns400()
    {
        using var sut = new BookingSut();
        // Table1 capacity = 2
        var req = new CreateReservationRequest(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(30), 90, GuestCount: 5);
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task Reserve_CancelledDoesNotBlock_Returns201()
    {
        using var sut = new BookingSut();
        var start = DateTime.UtcNow.AddMinutes(30);
        sut.SeedReservation(BookingTestIds.Table1, start, 90, ReservationStatus.Cancelled);
        var req = new CreateReservationRequest(Guid.NewGuid(), start, 90);
        var result = await sut.Controller.Reserve("1", req, default);
        Assert.Equal(201, result.Status());
    }

    //------- Cancel-------

    [Fact]
    public async Task Cancel_Confirmed_Returns200_Cancelled_WithReason()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90);

        var result = await sut.Controller.Cancel(r.TableReservationId, new CancelReservationRequest("guest cancel"), default);

        Assert.Equal(200, result.Status());
        var dto = result.Get<TableReservationDto>();
        Assert.Equal(ReservationStatus.Cancelled, dto.Status);
        Assert.Equal("guest cancel", dto.CancelReason);
        Assert.NotNull(dto.EndedAt);
    }

    [Fact]
    public async Task Cancel_NotFound_Returns404()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.Cancel(Guid.NewGuid(), new CancelReservationRequest(), default);
        Assert.Equal(404, result.Status());
    }

    [Fact]
    public async Task Cancel_AlreadyCancelled_Returns409()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90, ReservationStatus.Cancelled);
        var result = await sut.Controller.Cancel(r.TableReservationId, new CancelReservationRequest(), default);
        Assert.Equal(409, result.Status());
    }

    [Fact]
    public async Task Cancel_Seated_Returns409()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90, ReservationStatus.Seated);
        var result = await sut.Controller.Cancel(r.TableReservationId, new CancelReservationRequest(), default);
        Assert.Equal(409, result.Status());
    }

    [Fact]
    public async Task Cancel_FreesTable_ForOverlappingReserve()
    {
        using var sut = new BookingSut();
        var start = DateTime.UtcNow.AddMinutes(30);
        var r = sut.SeedReservation(BookingTestIds.Table1, start, 90);

        await sut.Controller.Cancel(r.TableReservationId, new CancelReservationRequest(), default);

        var result = await sut.Controller.Reserve("1", new CreateReservationRequest(Guid.NewGuid(), start, 90), default);
        Assert.Equal(201, result.Status()); // стол свободен после отмены
    }

    //------- Availability-------

    [Fact]
    public async Task Availability_FreeTable_ReturnsTrue_NoConflict()
    {
        using var sut = new BookingSut();
        var from = DateTime.UtcNow.AddMinutes(30);
        var result = await sut.Controller.CheckAvailability("1", from, from.AddMinutes(90), default);
        Assert.Equal(200, result.Status());
        var dto = result.Get<AvailabilityResultDto>();
        Assert.True(dto.Available);
        Assert.Null(dto.Conflict);
    }

    [Fact]
    public async Task Availability_Overlap_ReturnsFalse_WithConflict()
    {
        using var sut = new BookingSut();
        var from = DateTime.UtcNow.AddMinutes(30);
        sut.SeedReservation(BookingTestIds.Table1, from, 90); // [from, from+90)
        var result = await sut.Controller.CheckAvailability("1", from.AddMinutes(30), from.AddMinutes(90), default);
        var dto = result.Get<AvailabilityResultDto>();
        Assert.False(dto.Available);
        Assert.NotNull(dto.Conflict);
    }

    [Fact]
    public async Task Availability_CancelledDoesNotBlock_ReturnsTrue()
    {
        using var sut = new BookingSut();
        var from = DateTime.UtcNow.AddMinutes(30);
        sut.SeedReservation(BookingTestIds.Table1, from, 90, ReservationStatus.Cancelled);
        var result = await sut.Controller.CheckAvailability("1", from, from.AddMinutes(60), default);
        var dto = result.Get<AvailabilityResultDto>();
        Assert.True(dto.Available);
    }

    [Fact]
    public async Task Availability_ToBeforeFrom_Returns400()
    {
        using var sut = new BookingSut();
        var from = DateTime.UtcNow.AddMinutes(60);
        var result = await sut.Controller.CheckAvailability("1", from, from.AddMinutes(-30), default);
        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task Availability_TableNotFound_Returns404()
    {
        using var sut = new BookingSut();
        var from = DateTime.UtcNow.AddMinutes(30);
        var result = await sut.Controller.CheckAvailability("999", from, from.AddMinutes(60), default);
        Assert.Equal(404, result.Status());
    }

    //------- Table state-------

    [Fact]
    public async Task State_FreeTable_ReturnsFree()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.GetTableState("1", DateTime.UtcNow, default);
        Assert.Equal(200, result.Status());
        var dto = result.Get<TableStateDto>();
        Assert.Equal(TableOccupancy.Free, dto.Occupancy);
        Assert.Null(dto.ActiveReservation);
    }

    [Fact]
    public async Task State_WithinConfirmedWindow_ReturnsReserved_WithActive()
    {
        using var sut = new BookingSut();
        var now = DateTime.UtcNow;
        var r = sut.SeedReservation(BookingTestIds.Table1, now.AddMinutes(-10), 90, ReservationStatus.Confirmed);
        var result = await sut.Controller.GetTableState("1", now, default);
        var dto = result.Get<TableStateDto>();
        Assert.Equal(TableOccupancy.Reserved, dto.Occupancy);
        Assert.NotNull(dto.ActiveReservation);
        Assert.Equal(r.TableReservationId, dto.ActiveReservation!.ReservationId);
    }

    [Fact]
    public async Task State_Seated_ReturnsSeated()
    {
        using var sut = new BookingSut();
        var now = DateTime.UtcNow;
        sut.SeedReservation(BookingTestIds.Table1, now.AddMinutes(-10), 90, ReservationStatus.Seated);
        var result = await sut.Controller.GetTableState("1", now, default);
        Assert.Equal(TableOccupancy.Seated, result.Get<TableStateDto>().Occupancy);
    }

    [Fact]
    public async Task State_FutureConfirmed_ReturnsFree_WithNext()
    {
        using var sut = new BookingSut();
        var now = DateTime.UtcNow;
        var future = now.AddMinutes(60);
        sut.SeedReservation(BookingTestIds.Table1, future, 90, ReservationStatus.Confirmed);
        var result = await sut.Controller.GetTableState("1", now, default);
        var dto = result.Get<TableStateDto>();
        Assert.Equal(TableOccupancy.Free, dto.Occupancy);
        Assert.NotNull(dto.NextReservation);
        Assert.Equal(future, dto.NextReservation!.StartsAt);
    }

    [Fact]
    public async Task State_TableNotFound_Returns404()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.GetTableState("999", DateTime.UtcNow, default);
        Assert.Equal(404, result.Status());
    }

    //------- SetStatus (жизненный цикл)-------

    [Fact]
    public async Task Status_ConfirmedToSeated_Returns200()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90);
        var result = await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.Seated), default);
        Assert.Equal(200, result.Status());
        Assert.Equal(ReservationStatus.Seated, result.Get<TableReservationDto>().Status);
    }

    [Fact]
    public async Task Status_SeatedToCompleted_Returns200_WithEndedAt()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90, ReservationStatus.Seated);
        var result = await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.Completed), default);
        Assert.Equal(200, result.Status());
        var dto = result.Get<TableReservationDto>();
        Assert.Equal(ReservationStatus.Completed, dto.Status);
        Assert.NotNull(dto.EndedAt);
    }

    [Fact]
    public async Task Status_ConfirmedToNoShow_Returns200()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90);
        var result = await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.NoShow), default);
        Assert.Equal(200, result.Status());
        Assert.Equal(ReservationStatus.NoShow, result.Get<TableReservationDto>().Status);
    }

    [Fact]
    public async Task Status_InvalidTransition_Returns409()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90, ReservationStatus.Completed);
        var result = await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.Confirmed), default);
        Assert.Equal(409, result.Status());
    }

    [Fact]
    public async Task Status_CancelledCannotChange_Returns409()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90, ReservationStatus.Cancelled);
        var result = await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.Seated), default);
        Assert.Equal(409, result.Status());
    }

    [Fact]
    public async Task Status_Idempotent_SameStatusReturns200()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90, ReservationStatus.Confirmed);
        var result = await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.Confirmed), default);
        Assert.Equal(200, result.Status());
        Assert.Equal(ReservationStatus.Confirmed, result.Get<TableReservationDto>().Status);
    }

    [Fact]
    public async Task Status_NotFound_Returns404()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.SetStatus(Guid.NewGuid(), new SetReservationStatusRequest(ReservationStatus.Seated), default);
        Assert.Equal(404, result.Status());
    }

    //------- List-------

    [Fact]
    public async Task ListReservations_ReturnsForTable_SortedByStart()
    {
        using var sut = new BookingSut();
        var now = DateTime.UtcNow;
        var r1 = sut.SeedReservation(BookingTestIds.Table1, now.AddMinutes(180), 90);
        var r2 = sut.SeedReservation(BookingTestIds.Table1, now.AddMinutes(60), 90);
        sut.SeedReservation(BookingTestIds.Table2, now.AddMinutes(60), 90); // другой стол

        var result = await sut.Controller.ListReservations("1", null, null, default);
        var items = result.Get<IReadOnlyList<TableReservationDto>>();
        Assert.Equal(2, items.Count);
        Assert.Equal(r2.TableReservationId, items[0].ReservationId); // сортировка по StartsAt
        Assert.Equal(r1.TableReservationId, items[1].ReservationId);
    }

    [Fact]
    public async Task ListReservations_WindowFilter_ExcludesOutside()
    {
        using var sut = new BookingSut();
        var now = DateTime.UtcNow;
        sut.SeedReservation(BookingTestIds.Table1, now.AddMinutes(60), 60);   // [60,120)
        sut.SeedReservation(BookingTestIds.Table1, now.AddMinutes(300), 60);  // [300,360)

        // окно [90, 200): первая бронь пересекается (EndsAt=120 > 90), вторая нет (StartsAt=300 > 200)
        var result = await sut.Controller.ListReservations("1", now.AddMinutes(90), now.AddMinutes(200), default);
        var items = result.Get<IReadOnlyList<TableReservationDto>>();
        Assert.Single(items);
    }

    [Fact]
    public async Task ListTables_ReturnsAll_WithOccupancy()
    {
        using var sut = new BookingSut();
        var now = DateTime.UtcNow;
        sut.SeedReservation(BookingTestIds.Table1, now.AddMinutes(-10), 90, ReservationStatus.Confirmed);
        sut.SeedReservation(BookingTestIds.Table2, now.AddMinutes(-10), 90, ReservationStatus.Seated);

        var result = await sut.Controller.ListTables(now, default);
        var tables = result.Get<IReadOnlyList<TableOverviewDto>>();
        Assert.Equal(4, tables.Count); // Table1,2,3,5
        Assert.Equal(TableOccupancy.Reserved, tables.Single(t => t.TableNumber == "1").Occupancy);
        Assert.NotNull(tables.Single(t => t.TableNumber == "1").ActiveReservation);
        Assert.Equal(TableOccupancy.Seated, tables.Single(t => t.TableNumber == "2").Occupancy);
        Assert.Equal(TableOccupancy.Free, tables.Single(t => t.TableNumber == "3").Occupancy);
        Assert.Null(tables.Single(t => t.TableNumber == "3").ActiveReservation);
    }

    [Fact]
    public async Task GetReservation_NotFound_Returns404()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.GetReservation(Guid.NewGuid(), default);
        Assert.Equal(404, result.Status());
    }
}

/// <summary>
/// Тесты пуша событий хаба столов: после Reserve/Cancel/SetStatus контроллер должен слать
/// TableStatusChanged с актуальным обзором стола. Идемпотентный повтор статуса (без перехода) —
/// НЕ должен пушить (состояние не изменилось). CreateTable/DeleteTable/UpdateCapacity — отдельные события.
/// </summary>
public class BookingHubTests
{
    [Fact]
    public async Task Reserve_PushesTableStatusChanged()
    {
        using var sut = new BookingSut();
        var start = DateTime.UtcNow.AddMinutes(30);     // будущее: стол СЕЙЧАС свободен
        var req = new CreateReservationRequest(Guid.NewGuid(), start, 90, GuestName: "Иванов", GuestCount: 2);

        await sut.Controller.Reserve("1", req, default);

        var e = Assert.Single(sut.Client.StatusChanged);
        Assert.Equal("1", e.TableNumber);
        // Занятость — на момент now (семантика контроллера, см. комментарий в Reserve):
        // бронь на будущее не делает стол занятым сейчас; событие всё равно шлётся —
        // доске нужно пересчитать следующую бронь.
        Assert.Equal(TableOccupancy.Free, e.Table.Occupancy);
        Assert.Null(e.Table.ActiveReservation);
    }

    [Fact]
    public async Task Cancel_PushesTableStatusChanged_FreeAfterCancel()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90);

        await sut.Controller.Cancel(r.TableReservationId, new CancelReservationRequest(), default);

        var e = Assert.Single(sut.Client.StatusChanged);
        Assert.Equal("1", e.TableNumber);
        Assert.Equal(TableOccupancy.Free, e.Table.Occupancy);
        Assert.Null(e.Table.ActiveReservation);
    }

    [Fact]
    public async Task Status_Seated_PushesTableStatusChanged_Seated()
    {
        using var sut = new BookingSut();
        // Окно уже началось (момент now внутри), иначе посаженная бронь не «активна» сейчас.
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(-10), 90);

        await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.Seated), default);

        var e = Assert.Single(sut.Client.StatusChanged);
        Assert.Equal("1", e.TableNumber);
        Assert.Equal(TableOccupancy.Seated, e.Table.Occupancy);
    }

    [Fact]
    public async Task Status_IdempotentRepeat_DoesNotPush()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90, ReservationStatus.Confirmed);

        var result = await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.Confirmed), default);

        Assert.Equal(200, result.Status());
        Assert.Equal(0, sut.Client.TotalNotifications); // состояние не сменилось — пуша нет
    }

    [Fact]
    public async Task Status_Conflict_NoPush()
    {
        using var sut = new BookingSut();
        var r = sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(30), 90, ReservationStatus.Completed);

        var result = await sut.Controller.SetStatus(r.TableReservationId, new SetReservationStatusRequest(ReservationStatus.Confirmed), default);
        Assert.Equal(409, result.Status());
        Assert.Equal(0, sut.Client.TotalNotifications);
    }
}

/// <summary>
/// Тесты управления столами: создание (POST /api/tables), удаление (DELETE), смена вместимости (PATCH).
/// Создание идемпотентно по номеру (повтор => 200 + тот же стол). Удаление блокируется активной/будущей
/// бронью. Смена вместимости блокируется, если у активной брони гостей больше новой вместимости.
/// </summary>
public class TableManagementTests
{
    [Fact]
    public async Task CreateTable_HappyPath_Returns201_Free_PushesCreated()
    {
        using var sut = new BookingSut();
        var req = new CreateTableRequest(Guid.NewGuid(), "9", 4);

        var result = await sut.Controller.CreateTable(req, default);

        Assert.Equal(201, result.Status());
        var dto = result.Get<TableOverviewDto>();
        Assert.Equal("9", dto.TableNumber);
        Assert.Equal(4, dto.Capacity);
        Assert.Equal(TableOccupancy.Free, dto.Occupancy);
        var e = Assert.Single(sut.Client.Created);
        Assert.Equal("9", e.TableNumber);
        Assert.Equal(4, e.Table.Capacity);
    }

    [Fact]
    public async Task CreateTable_RepeatNumber_Returns200_Existing_NoSecondPush()
    {
        using var sut = new BookingSut();
        var req = new CreateTableRequest(Guid.NewGuid(), "9", 4);
        await sut.Controller.CreateTable(req, default);
        sut.Client.Clear();

        // Повтор того же номера — вернётся существующий стол (200), без нового пуша.
        var second = await sut.Controller.CreateTable(new CreateTableRequest(Guid.NewGuid(), "9", 4), default);
        Assert.Equal(200, second.Status());
        Assert.Equal("9", second.Get<TableOverviewDto>().TableNumber);
        Assert.Equal(0, sut.Client.TotalNotifications);
    }

    [Fact]
    public async Task CreateTable_InvalidCapacity_Returns400()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.CreateTable(new CreateTableRequest(Guid.NewGuid(), "9", 0), default);
        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task CreateTable_EmptyNumber_Returns400()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.CreateTable(new CreateTableRequest(Guid.NewGuid(), "  ", 4), default);
        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task DeleteTable_Free_Returns204_PushesDeleted()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.DeleteTable("3", default); // Table3 — свободен

        Assert.Equal(204, result.Status());
        var e = Assert.Single(sut.Client.Deleted);
        Assert.Equal("3", e.TableNumber);
    }

    [Fact]
    public async Task DeleteTable_WithFutureReservation_Returns409_NoPush()
    {
        using var sut = new BookingSut();
        sut.SeedReservation(BookingTestIds.Table1, DateTime.UtcNow.AddMinutes(60), 90); // будущая Confirmed

        var result = await sut.Controller.DeleteTable("1", default);
        Assert.Equal(409, result.Status());
        Assert.Equal(0, sut.Client.TotalNotifications);
    }

    [Fact]
    public async Task DeleteTable_NotFound_Returns404()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.DeleteTable("999", default);
        Assert.Equal(404, result.Status());
    }

    [Fact]
    public async Task UpdateCapacity_HappyPath_Returns200_PushesCapacityChanged()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.UpdateTableCapacity("3", new UpdateTableCapacityRequest(8), default);

        Assert.Equal(200, result.Status());
        Assert.Equal(8, result.Get<TableOverviewDto>().Capacity);
        var e = Assert.Single(sut.Client.CapacityChanged);
        Assert.Equal("3", e.TableNumber);
        Assert.Equal(8, e.Table.Capacity);
    }

    [Fact]
    public async Task UpdateCapacity_BelowActiveGuestCount_Returns409_NoPush()
    {
        using var sut = new BookingSut();
        // Table2 cap 4, активная бронь с 4 гостями.
        sut.SeedReservation(BookingTestIds.Table2, DateTime.UtcNow.AddMinutes(-10), 90,
            ReservationStatus.Seated, guestCount: 4);

        var result = await sut.Controller.UpdateTableCapacity("2", new UpdateTableCapacityRequest(2), default);
        Assert.Equal(409, result.Status());
        Assert.Equal(0, sut.Client.TotalNotifications);
    }

    [Fact]
    public async Task UpdateCapacity_NotFound_Returns404()
    {
        using var sut = new BookingSut();
        var result = await sut.Controller.UpdateTableCapacity("999", new UpdateTableCapacityRequest(4), default);
        Assert.Equal(404, result.Status());
    }
}
