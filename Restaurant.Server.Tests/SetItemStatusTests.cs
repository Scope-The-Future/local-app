using Restaurant.Domain;
using Restaurant.Contracts.Orders.DTO;

namespace Restaurant.Server.Tests;

public class SetItemStatusTests
{
    private static readonly Guid Op = Guid.NewGuid();

    private static async Task<(Guid orderId, Guid itemId)> Seed(Sut sut, OrderItemStatus status)
    {
        var (order, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, itemStatus: status);
        return (order.OrderId, item.OrderItemId);
    }

    private static async Task AssertNotified(Sut sut, Guid orderId, Guid itemId, OrderItemStatus old, OrderItemStatus now)
    {
        var ev = Assert.Single(sut.Client.ItemStatusChanged);
        Assert.Equal(orderId, ev.OrderId);
        Assert.Equal(itemId, ev.ItemId);
        Assert.Equal(old, ev.OldStatus);
        Assert.Equal(now, ev.NewStatus);
        Assert.Equal(1, sut.Client.TotalNotifications);   // только это событие, ничего больше
    }

    [Fact]
    public async Task Accepted_to_InProgress_sets_AcceptedAt_and_notifies()
    {
        using var sut = new Sut();
        var (orderId, itemId) = await Seed(sut, OrderItemStatus.Accepted);

        var result = await sut.Controller.SetItemStatus(itemId,
            new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Op), CancellationToken.None);

        Assert.Equal(200, result.Status());
        Assert.NotNull(result.Get<OrderItemDto>().AcceptedAt);
        await AssertNotified(sut, orderId, itemId, OrderItemStatus.Accepted, OrderItemStatus.InProgress);
    }

    [Fact]
    public async Task InProgress_to_Ready_sets_ReadyAt_and_notifies()
    {
        using var sut = new Sut();
        var (orderId, itemId) = await Seed(sut, OrderItemStatus.InProgress);

        var result = await sut.Controller.SetItemStatus(itemId,
            new SetOrderItemStatusRequest(OrderItemStatus.Ready, Op), CancellationToken.None);

        Assert.Equal(200, result.Status());
        Assert.NotNull(result.Get<OrderItemDto>().ReadyAt);
        await AssertNotified(sut, orderId, itemId, OrderItemStatus.InProgress, OrderItemStatus.Ready);
    }

    [Fact]
    public async Task Ready_to_Served_sets_ServedAt_and_notifies()
    {
        using var sut = new Sut();
        var (orderId, itemId) = await Seed(sut, OrderItemStatus.Ready);

        var result = await sut.Controller.SetItemStatus(itemId,
            new SetOrderItemStatusRequest(OrderItemStatus.Served, Op), CancellationToken.None);

        Assert.Equal(200, result.Status());
        Assert.NotNull(result.Get<OrderItemDto>().ServedAt);
        await AssertNotified(sut, orderId, itemId, OrderItemStatus.Ready, OrderItemStatus.Served);
    }

    [Fact]
    public async Task Idempotent_same_status_returns_200_no_notification()
    {
        using var sut = new Sut();
        var (_, itemId) = await Seed(sut, OrderItemStatus.InProgress);

        var result = await sut.Controller.SetItemStatus(itemId,
            new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Op), CancellationToken.None);

        Assert.Equal(200, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Backwards_Ready_to_InProgress_returns_409_no_notification()
    {
        using var sut = new Sut();
        var (_, itemId) = await Seed(sut, OrderItemStatus.Ready);
        var result = await sut.Controller.SetItemStatus(itemId,
            new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Op), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Skip_Accepted_to_Ready_returns_409_no_notification()
    {
        using var sut = new Sut();
        var (_, itemId) = await Seed(sut, OrderItemStatus.Accepted);
        var result = await sut.Controller.SetItemStatus(itemId,
            new SetOrderItemStatusRequest(OrderItemStatus.Ready, Op), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Cancelled_item_cannot_change_status_409()
    {
        using var sut = new Sut();
        var (_, itemId) = await Seed(sut, OrderItemStatus.Cancelled);
        var result = await sut.Controller.SetItemStatus(itemId,
            new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Op), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Missing_item_returns_404_no_notification()
    {
        using var sut = new Sut();
        var result = await sut.Controller.SetItemStatus(Guid.NewGuid(),
            new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Op), CancellationToken.None);
        Assert.Equal(404, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Empty_OperationId_returns_400()
    {
        using var sut = new Sut();
        var (_, itemId) = await Seed(sut, OrderItemStatus.Accepted);
        var result = await sut.Controller.SetItemStatus(itemId,
            new SetOrderItemStatusRequest(OrderItemStatus.InProgress, Guid.Empty), CancellationToken.None);
        Assert.Equal(400, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }
}
