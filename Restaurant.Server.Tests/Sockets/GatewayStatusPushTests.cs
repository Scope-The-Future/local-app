using Microsoft.Extensions.DependencyInjection;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;
using Restaurant.Gateway.V1;
using Restaurant.Server.Controllers;
using Restaurant.Server.Hubs;

namespace Restaurant.Server.Tests.Sockets;

public sealed class GatewayStatusPushTests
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

    private static Task<Frame> WaitStatusChangedAsync(FakeGateway gateway, string orderId)
        => gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.OrderStatusChanged
                && f.OrderStatusChanged.OrderId == orderId,
            TimeSpan.FromSeconds(15));

    [Fact]
    public async Task ItemStatusChange_PushesOrderStatusChangedFrame_AndWritesOutbox()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, item) = sut.SeedOrderWithItem(TestIds.Borsch, stationId: 1, unitPrice: 350m, qty: 2);

        // Смена статуса позиции — как её делает дисплей кухни: контроллер из DI-скопа точки,
        // нотификатор внутри — декоратор OrderHubNotifierWithSync.
        using (var scope = sut.Scopes.CreateScope())
        {
            var controller = scope.ServiceProvider.GetRequiredService<OrderController>();
            var result = await controller.SetItemStatus(
                item.OrderItemId,
                new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Guid.NewGuid()),
                CancellationToken.None);
            Assert.Equal(200, result.Status());
        }

        var frame = await WaitStatusChangedAsync(gateway, order.OrderId.ToString());
        var psc = frame.OrderStatusChanged;

        Assert.Equal(item.OrderItemId.ToString(), psc.ItemId);          // конкретная позиция
        Assert.Equal("accepted", psc.OldStatus);                        // DbCode OrderItemStatus
        Assert.Equal("in_progress", psc.NewStatus);
        Assert.Equal(sut.PointId.ToString(), psc.PointId);
        Assert.True(Guid.TryParse(psc.EventId, out _), "event_id — ключ идемпотентности");
        Assert.True(psc.AtUnixMs > DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeMilliseconds());

        // Дублирование в durable-канал: outbox-событие с теми же кодами статусов.
        Assert.Contains(sut.OutboxRows(), r =>
            r.Type == "order_item.status_changed"
            && r.DataJson.Contains(item.OrderItemId.ToString())
            && r.DataJson.Contains("\"old_status\":\"accepted\"")
            && r.DataJson.Contains("\"new_status\":\"in_progress\""));

        // Локальный хаб (официанты) получил то же событие.
        Assert.Single(sut.HubClient.ItemStatusChanged);
        Assert.Equal(item.OrderItemId, sut.HubClient.ItemStatusChanged[0].ItemId);
    }

    [Fact]
    public async Task OrderStatusChange_PushesFrameWithEmptyItemId_AndWritesOutbox()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, item) = sut.SeedOrderWithItem(TestIds.Coffee, stationId: 2, unitPrice: 150m, qty: 1);

        using (var scope = sut.Scopes.CreateScope())
        {
            var controller = scope.ServiceProvider.GetRequiredService<OrderController>();
            var result = await controller.SetOrderStatus(
                order.OrderId,
                new SetOrderStatusRequest(OrderStatus.Cooking, Guid.NewGuid()),
                CancellationToken.None);
            Assert.Equal(200, result.Status());
        }

        var psc = (await WaitStatusChangedAsync(gateway, order.OrderId.ToString())).OrderStatusChanged;

        Assert.Equal("", psc.ItemId);                                   // пусто = заказ целиком
        Assert.Equal("accepted", psc.OldStatus);                        // DbCode OrderStatus
        Assert.Equal("cooking", psc.NewStatus);
        Assert.Equal(sut.PointId.ToString(), psc.PointId);

        Assert.Contains(sut.OutboxRows(), r =>
            r.Type == "order.status_changed"
            && r.DataJson.Contains(order.OrderId.ToString())
            && r.DataJson.Contains("\"new_status\":\"cooking\""));

        Assert.Single(sut.HubClient.StatusChanged);
    }

    [Fact]
    public async Task OccupiedTable_DecoratorPushesTableStatusChangedFrameWithActiveReservation()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // АКТИВНАЯ бронь: сидит сейчас (момент внутри [StartsAt, EndsAt)).
        var startsAt = DateTime.UtcNow.AddMinutes(-10);
        var reservationId = sut.SeedReservation(startsAt, 90);

        // Декоратор вызывается BookingController'ом после SaveChanges с готовым overview;
        // здесь зовём его напрямую с тем же payload (мэтр посадил гостей за стол 5).
        var active = new TableReservationDto(
            reservationId, TestIds.Table5, "5", 4,
            startsAt, startsAt.AddMinutes(90), 90, ReservationStatus.Confirmed,
            "Иванов", 2, null, null, Guid.NewGuid(),
            startsAt, startsAt, null, null);
        var overview = new TableOverviewDto("5", 4, TableOccupancy.Reserved, active);

        using (var scope = sut.Scopes.CreateScope())
        {
            var notifier = scope.ServiceProvider.GetRequiredService<IBookingHubNotifier>();
            await notifier.NotifyTableStatusChangedAsync("5", overview, DateTime.UtcNow);
        }

        var frame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.TableStatusChanged
                && f.TableStatusChanged.TableNumber == "5",
            TimeSpan.FromSeconds(15));
        var tsc = frame.TableStatusChanged;

        Assert.Equal("reserved", tsc.Occupancy);
        Assert.Equal(reservationId.ToString(), tsc.ActiveReservationId);
        Assert.Equal("confirmed", tsc.ActiveReservationStatus);
        Assert.Equal(sut.PointId.ToString(), tsc.PointId);
        Assert.True(Guid.TryParse(tsc.EventId, out _));

        // Дубль в облако + локальная доска получили то же событие.
        Assert.Contains(sut.OutboxRows(), r => r.Type == "reservation.status_changed"
            && r.DataJson.Contains("\"reserved\""));
        Assert.Single(sut.BookingClient.StatusChanged);
    }

    [Fact]
    public async Task ItemStatusChange_IdempotentRetry_DoesNotPushFrame()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, item) = sut.SeedOrderWithItem(TestIds.Borsch, stationId: 1, unitPrice: 350m, qty: 1);

        using (var scope = sut.Scopes.CreateScope())
        {
            var controller = scope.ServiceProvider.GetRequiredService<OrderController>();

            // Первый вызов переводит Accepted -> InProgress и пушит.
            var first = await controller.SetItemStatus(
                item.OrderItemId,
                new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Guid.NewGuid()),
                CancellationToken.None);
            Assert.Equal(200, first.Status());

            // Повтор с тем же статусом — идемпотентный 200 БЕЗ нотификации (контроллер так устроен).
            var retry = await controller.SetItemStatus(
                item.OrderItemId,
                new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Guid.NewGuid()),
                CancellationToken.None);
            Assert.Equal(200, retry.Status());
        }

        // Ровно один кадр пуша и одно outbox-событие — дубль не плодит ни того, ни другого.
        await WaitStatusChangedAsync(gateway, order.OrderId.ToString());
        await Task.Delay(300); // даём возможному лишнему кадру время дойти
        Assert.Single(gateway.Received, f => f.BodyCase == Frame.BodyOneofCase.OrderStatusChanged);
        Assert.Single(sut.OutboxRows(), r => r.Type == "order_item.status_changed");
    }
}