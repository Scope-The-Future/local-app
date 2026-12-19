using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;

namespace Restaurant.Server.Tests;

public class CancelItemTests
{
    [Fact]
    public async Task Cancel_accepted_item_cancels_and_recomputes_and_notifies()
    {
        using var sut = new Sut();
        var (order, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);   // TotalAmount=350

        var result = await sut.Controller.CancelItem(item.OrderItemId, new CancelRequest("wrong dish"), CancellationToken.None);

        Assert.Equal(200, result.Status());
        var dto = result.Get<OrderItemDto>();
        Assert.Equal(OrderItemStatus.Cancelled, dto.Status);
        Assert.Equal("wrong dish", dto.CancelReason);
        Assert.NotNull(dto.CancelledAt);

        // Отменённая позиция выходит из суммы заказа.
        var orderDto = (await sut.Controller.GetById(order.OrderId, CancellationToken.None)).Get<OrderDto>();
        Assert.Equal(0m, orderDto.TotalAmount);

        // CancelItem пушит OrderItemStatusChanged(Cancelled), чтобы все дисплеи (кухня/официант)
        // убрали карточку без доп. GET — иначе отмена видна только на инициировавшем её дисплее.
        var e = Assert.Single(sut.Client.ItemStatusChanged);
        Assert.Equal(item.OrderItemId, e.ItemId);
        Assert.Equal(order.OrderId, e.OrderId);
        Assert.Equal(OrderItemStatus.Accepted, e.OldStatus);
        Assert.Equal(OrderItemStatus.Cancelled, e.NewStatus);
        Assert.Equal(1, sut.Client.TotalNotifications); // ровно одно событие, не больше
    }

    [Fact]
    public async Task Cancel_served_returns_409_no_notification()
    {
        using var sut = new Sut();
        var (_, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, itemStatus: OrderItemStatus.Served);
        var result = await sut.Controller.CancelItem(item.OrderItemId, new CancelRequest("x"), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Cancel_already_cancelled_returns_409_no_notification()
    {
        using var sut = new Sut();
        var (_, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, itemStatus: OrderItemStatus.Cancelled);
        var result = await sut.Controller.CancelItem(item.OrderItemId, new CancelRequest("x"), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Cancel_missing_returns_404_no_notification()
    {
        using var sut = new Sut();
        var result = await sut.Controller.CancelItem(Guid.NewGuid(), new CancelRequest("x"), CancellationToken.None);
        Assert.Equal(404, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }
}