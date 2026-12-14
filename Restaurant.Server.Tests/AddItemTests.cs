using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;

namespace Restaurant.Server.Tests;

public class AddItemTests
{
    private static AddOrderItemRequest AddReq(Guid opId, Guid dish, int qty) =>
        new(opId, new CreateOrderItemRequest(dish, qty, null, null, null));

    [Fact]
    public async Task AddItem_to_accepted_creates_item_recomputes_and_notifies_OrderItemsAdded()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);  // TotalAmount=350
        var opId = Guid.NewGuid();

        var result = await sut.Controller.AddItem(order.OrderId, AddReq(opId, TestIds.Coffee, 2), CancellationToken.None);

        Assert.Equal(201, result.Status());
        var dto = result.Get<OrderItemDto>();
        Assert.Equal("Эспрессо", dto.MenuItemName);
        Assert.Equal("bar", dto.StationCode);
        Assert.Equal(150m, dto.UnitPrice);
        Assert.Equal(2, dto.Qty);

        // Один запрос → ровно одно OrderItemsAdded с обновлённой суммой заказа.
        var ev = Assert.Single(sut.Client.ItemsAdded);
        Assert.Equal(order.OrderId, ev.OrderId);
        Assert.Equal(650m, ev.TotalAmount);   // 350 + 150*2
        Assert.Single(ev.AddedItems);
        Assert.Equal(dto.OrderItemId, ev.AddedItems[0].OrderItemId);
        Assert.Empty(sut.Client.Created);
        Assert.Empty(sut.Client.StatusChanged);
    }

    [Fact]
    public async Task AddItem_idempotent_same_OperationId_returns_200_no_extra_notification()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);
        var opId = Guid.NewGuid();

        var first = await sut.Controller.AddItem(order.OrderId, AddReq(opId, TestIds.Coffee, 1), CancellationToken.None);
        sut.Client.Clear();

        var second = await sut.Controller.AddItem(order.OrderId, AddReq(opId, TestIds.Coffee, 1), CancellationToken.None);

        Assert.Equal(200, second.Status());   // не 201 — позиция уже добавлена
        Assert.Equal(first.Get<OrderItemDto>().OrderItemId,
                     second.Get<OrderItemDto>().OrderItemId);
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task AddItem_to_cancelled_returns_409_no_notification()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, orderStatus: OrderStatus.Cancelled);
        var result = await sut.Controller.AddItem(order.OrderId, AddReq(Guid.NewGuid(), TestIds.Coffee, 1), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task AddItem_to_paid_returns_409_no_notification()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, orderStatus: OrderStatus.Paid);
        var result = await sut.Controller.AddItem(order.OrderId, AddReq(Guid.NewGuid(), TestIds.Coffee, 1), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task AddItem_missing_OperationId_returns_400()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);
        var result = await sut.Controller.AddItem(order.OrderId, AddReq(Guid.Empty, TestIds.Coffee, 1), CancellationToken.None);
        Assert.Equal(400, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task AddItem_qty_lt_1_returns_400()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);
        var result = await sut.Controller.AddItem(order.OrderId, AddReq(Guid.NewGuid(), TestIds.Coffee, 0), CancellationToken.None);
        Assert.Equal(400, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task AddItem_unknown_dish_returns_404()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);
        var result = await sut.Controller.AddItem(order.OrderId, AddReq(Guid.NewGuid(), Guid.NewGuid(), 1), CancellationToken.None);
        Assert.Equal(404, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task AddItem_unavailable_dish_returns_409()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);
        var result = await sut.Controller.AddItem(order.OrderId, AddReq(Guid.NewGuid(), TestIds.Unavailable, 1), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task AddItem_stoplisted_dish_returns_409()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);
        var result = await sut.Controller.AddItem(order.OrderId, AddReq(Guid.NewGuid(), TestIds.Stopped, 1), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }
}
