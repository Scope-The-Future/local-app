using Restaurant.Domain;
using Restaurant.Contracts.Orders.DTO;

namespace Restaurant.Server.Tests;

public class SetOrderStatusTests
{
    private static readonly Guid Op = Guid.NewGuid();

    private static async Task<(Guid orderId, Guid itemId)> Seed(Sut sut, OrderStatus status)
    {
        var (order, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, orderStatus: status);
        return (order.OrderId, item.OrderItemId);
    }

    private static async Task AssertNotified(Sut sut, Guid orderId, OrderStatus old, OrderStatus now)
    {
        var ev = Assert.Single(sut.Client.StatusChanged);
        Assert.Equal(orderId, ev.OrderId);
        Assert.Equal(old, ev.OldStatus);
        Assert.Equal(now, ev.NewStatus);
        Assert.Equal(1, sut.Client.TotalNotifications);
    }

    [Fact]
    public async Task Accepted_to_Cooking_notifies()
    {
        using var sut = new Sut();
        var (orderId, _) = await Seed(sut, OrderStatus.Accepted);
        var result = await sut.Controller.SetOrderStatus(orderId,
            new SetOrderStatusRequest(OrderStatus.Cooking, Op), CancellationToken.None);
        Assert.Equal(200, result.Status());
        await AssertNotified(sut, orderId, OrderStatus.Accepted, OrderStatus.Cooking);
    }

    [Fact]
    public async Task Cooking_to_Ready_notifies()
    {
        using var sut = new Sut();
        var (orderId, _) = await Seed(sut, OrderStatus.Cooking);
        var result = await sut.Controller.SetOrderStatus(orderId,
            new SetOrderStatusRequest(OrderStatus.Ready, Op), CancellationToken.None);
        Assert.Equal(200, result.Status());
        await AssertNotified(sut, orderId, OrderStatus.Cooking, OrderStatus.Ready);
    }

    [Fact]
    public async Task Ready_to_Served_notifies()
    {
        using var sut = new Sut();
        var (orderId, _) = await Seed(sut, OrderStatus.Ready);
        var result = await sut.Controller.SetOrderStatus(orderId,
            new SetOrderStatusRequest(OrderStatus.Served, Op), CancellationToken.None);
        Assert.Equal(200, result.Status());
        await AssertNotified(sut, orderId, OrderStatus.Ready, OrderStatus.Served);
    }

    [Fact]
    public async Task Served_to_Paid_sets_ClosedAt_and_notifies()
    {
        using var sut = new Sut();
        var (orderId, _) = await Seed(sut, OrderStatus.Served);
        var result = await sut.Controller.SetOrderStatus(orderId,
            new SetOrderStatusRequest(OrderStatus.Paid, Op), CancellationToken.None);
        Assert.Equal(200, result.Status());
        Assert.NotNull(result.Get<OrderDto>().ClosedAt);
        await AssertNotified(sut, orderId, OrderStatus.Served, OrderStatus.Paid);
    }

    [Fact]
    public async Task Idempotent_same_status_returns_200_no_notification()
    {
        using var sut = new Sut();
        var (orderId, _) = await Seed(sut, OrderStatus.Cooking);
        var result = await sut.Controller.SetOrderStatus(orderId,
            new SetOrderStatusRequest(OrderStatus.Cooking, Op), CancellationToken.None);
        Assert.Equal(200, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Backwards_Ready_to_Cooking_returns_409_no_notification()
    {
        using var sut = new Sut();
        var (orderId, _) = await Seed(sut, OrderStatus.Ready);
        var result = await sut.Controller.SetOrderStatus(orderId,
            new SetOrderStatusRequest(OrderStatus.Cooking, Op), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Cancelled_order_cannot_change_status_409()
    {
        using var sut = new Sut();
        var (orderId, _) = await Seed(sut, OrderStatus.Cancelled);
        var result = await sut.Controller.SetOrderStatus(orderId,
            new SetOrderStatusRequest(OrderStatus.Paid, Op), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Missing_order_returns_404_no_notification()
    {
        using var sut = new Sut();
        var result = await sut.Controller.SetOrderStatus(Guid.NewGuid(),
            new SetOrderStatusRequest(OrderStatus.Cooking, Op), CancellationToken.None);
        Assert.Equal(404, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Empty_OperationId_returns_400()
    {
        using var sut = new Sut();
        var (orderId, _) = await Seed(sut, OrderStatus.Accepted);
        var result = await sut.Controller.SetOrderStatus(orderId,
            new SetOrderStatusRequest(OrderStatus.Cooking, Guid.Empty), CancellationToken.None);
        Assert.Equal(400, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }
}
