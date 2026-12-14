using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;

namespace Restaurant.Server.Tests;

public class UpdateItemTests
{
    [Fact]
    public async Task Update_accepted_qty_changes_and_recomputes_no_notification()
    {
        using var sut = new Sut();
        var (order, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);   // 350

        var result = await sut.Controller.UpdateItem(item.OrderItemId,
            new UpdateOrderItemRequest(Qty: 3, Course: 2, Seat: (short)1, Notes: "без лука"), CancellationToken.None);

        Assert.Equal(200, result.Status());
        var dto = result.Get<OrderItemDto>();
        Assert.Equal(3, dto.Qty);
        Assert.Equal(2, dto.Course);
        Assert.Equal((short)1, dto.Seat);
        Assert.Equal("без лука", dto.Notes);

        // Сумма заказа пересчитана по новой qty.
        var orderDto = (await sut.Controller.GetById(order.OrderId, CancellationToken.None)).Get<OrderDto>();
        Assert.Equal(1050m, orderDto.TotalAmount);   // 350 * 3

        // UpdateItem не нотифицирует (не входит в список пуш-событий).
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Update_non_accepted_returns_409()
    {
        using var sut = new Sut();
        var (_, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, itemStatus: OrderItemStatus.InProgress);
        var result = await sut.Controller.UpdateItem(item.OrderItemId, new UpdateOrderItemRequest(2, null, null, null), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Update_qty_lt_1_returns_400()
    {
        using var sut = new Sut();
        var (_, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);
        var result = await sut.Controller.UpdateItem(item.OrderItemId, new UpdateOrderItemRequest(0, null, null, null), CancellationToken.None);
        Assert.Equal(400, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Update_missing_returns_404()
    {
        using var sut = new Sut();
        var result = await sut.Controller.UpdateItem(Guid.NewGuid(), new UpdateOrderItemRequest(2, null, null, null), CancellationToken.None);
        Assert.Equal(404, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }
}
