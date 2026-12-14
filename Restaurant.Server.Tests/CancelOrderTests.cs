using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;

namespace Restaurant.Server.Tests;

public class CancelOrderTests
{
    [Fact]
    public async Task Cancel_accepted_cancels_non_served_items_recomputes_and_notifies_OrderCancelled()
    {
        using var sut = new Sut();
        // Одна Served (350) + одна Accepted (150) => TotalAmount=500, после отмены остаётся Served=350.
        var order = sut.SeedOrderWithItems(
            new OrderItem { MenuItemId = TestIds.Borsch, StationId = 1, DishName = null, UnitPrice = 350m, Qty = 1, Status = OrderItemStatus.Served, ServedAt = DateTime.UtcNow },
            new OrderItem { MenuItemId = TestIds.Coffee, StationId = 2, DishName = null, UnitPrice = 150m, Qty = 1, Status = OrderItemStatus.Accepted });

        var result = await sut.Controller.CancelOrder(order.OrderId, new CancelRequest("guest left"), CancellationToken.None);

        Assert.Equal(200, result.Status());
        var dto = result.Get<OrderDto>();
        Assert.Equal(OrderStatus.Cancelled, dto.Status);
        Assert.Equal("guest left", dto.CancelReason);
        Assert.NotNull(dto.ClosedAt);
        Assert.Equal(350m, dto.TotalAmount);   // только Served остался в сумме
        Assert.All(dto.Items, i => Assert.True(i.Status is OrderItemStatus.Served or OrderItemStatus.Cancelled));

        // Отмена — отдельное событие OrderCancelled (НЕ OrderStatusChanged), ровно одно.
        var ev = Assert.Single(sut.Client.Cancelled);
        Assert.Equal(order.OrderId, ev.OrderId);
        Assert.Equal("guest left", ev.Reason);
        Assert.Equal(OrderStatus.Cancelled, ev.Order.Status);
        Assert.Empty(sut.Client.Created);
    }

    [Fact]
    public async Task Cancel_already_cancelled_returns_409_no_notification()
    {
        using var sut = new Sut();
        var order = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, orderStatus: OrderStatus.Cancelled).Order;

        var result = await sut.Controller.CancelOrder(order.OrderId, new CancelRequest("x"), CancellationToken.None);

        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Cancel_paid_returns_409_no_notification()
    {
        using var sut = new Sut();
        var order = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, orderStatus: OrderStatus.Paid).Order;

        var result = await sut.Controller.CancelOrder(order.OrderId, new CancelRequest("x"), CancellationToken.None);

        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Cancel_missing_returns_404_no_notification()
    {
        using var sut = new Sut();
        var result = await sut.Controller.CancelOrder(Guid.NewGuid(), new CancelRequest("x"), CancellationToken.None);
        Assert.Equal(404, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }
}
