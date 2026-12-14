using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;

namespace Restaurant.Server.Tests;

public class CreateOrderTests
{
    private static CreateOrderRequest Req(Guid opId, params (Guid dish, int qty)[] lines) =>
        new(opId, TableNumber: null, Covers: (short)2,
            Items: lines.Select(l => new CreateOrderItemRequest(l.dish, l.qty, null, null, null)).ToArray());

    [Fact]
    public async Task Create_valid_order_returns_201_and_notifies_OrderCreated()
    {
        using var sut = new Sut();
        var opId = Guid.NewGuid();

        var result = await sut.Controller.Create(Req(opId, (TestIds.Borsch, 2)), CancellationToken.None);

        Assert.Equal(201, result.Status());
        var dto = result.Get<OrderDto>();
        Assert.Equal(1, dto.Number);                 // первый заказ на пустой БД
        Assert.Equal(OrderStatus.Accepted, dto.Status);
        Assert.Equal(700m, dto.TotalAmount);          // 350 * 2
        Assert.Single(dto.Items);
        Assert.Equal("Борщ", dto.Items[0].MenuItemName);     // DishName-снапшот = s.Name
        Assert.Equal("kitchen", dto.Items[0].StationCode);   // nav-resolve PreparationStation.Code
        Assert.Equal(350m, dto.Items[0].UnitPrice);

        // Один запрос → ровно одно уведомление OrderCreated (и ничего другого).
        var created = Assert.Single(sut.Client.Created);
        Assert.Equal(dto.OrderId, created.OrderId);
        Assert.Equal(dto.OrderId, created.Order.OrderId);
        Assert.Equal(0, sut.Client.Cancelled.Count + sut.Client.ItemStatusChanged.Count
                         + sut.Client.StatusChanged.Count + sut.Client.ItemsAdded.Count);
    }

    [Fact]
    public async Task Create_with_table_resolves_TableId_and_number()
    {
        using var sut = new Sut();
        var opId = Guid.NewGuid();
        var req = new CreateOrderRequest(opId, "5", (short)4,
            new[] { new CreateOrderItemRequest(TestIds.Coffee, 1, null, null, null) });

        var result = await sut.Controller.Create(req, CancellationToken.None);

        Assert.Equal(201, result.Status());
        var dto = result.Get<OrderDto>();
        Assert.Equal("5", dto.TableNumber);
        Assert.NotNull(dto.TableId);
        Assert.Equal((short)4, dto.Covers);
        Assert.Single(sut.Client.Created);
    }

    [Fact]
    public async Task Create_second_order_gets_next_number()
    {
        using var sut = new Sut();
        await sut.Controller.Create(Req(Guid.NewGuid(), (TestIds.Borsch, 1)), CancellationToken.None);
        sut.Client.Clear();

        var second = await sut.Controller.Create(Req(Guid.NewGuid(), (TestIds.Coffee, 1)), CancellationToken.None);

        Assert.Equal(201, second.Status());
        Assert.Equal(2, second.Get<OrderDto>().Number);
        Assert.Single(sut.Client.Created);
    }

    [Fact]
    public async Task Create_idempotent_same_OperationId_returns_200_same_order_no_extra_notification()
    {
        using var sut = new Sut();
        var opId = Guid.NewGuid();

        var first = await sut.Controller.Create(Req(opId, (TestIds.Borsch, 1)), CancellationToken.None);
        sut.Client.Clear();

        var second = await sut.Controller.Create(Req(opId, (TestIds.Borsch, 1)), CancellationToken.None);

        Assert.Equal(200, second.Status());                      // не 201 — заказ уже существует
        Assert.Equal(first.Get<OrderDto>().OrderId,
                     second.Get<OrderDto>().OrderId);
        Assert.False(sut.Client.AnyNotifications);              // повтор → без уведомления
    }

    [Fact]
    public async Task Create_missing_OperationId_returns_400_no_notification()
    {
        using var sut = new Sut();
        var result = await sut.Controller.Create(Req(Guid.Empty, (TestIds.Borsch, 1)), CancellationToken.None);
        Assert.Equal(400, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Create_empty_items_returns_400()
    {
        using var sut = new Sut();
        var result = await sut.Controller.Create(
            new CreateOrderRequest(Guid.NewGuid(), null, (short)2, Array.Empty<CreateOrderItemRequest>()),
            CancellationToken.None);
        Assert.Equal(400, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Create_qty_lt_1_returns_400()
    {
        using var sut = new Sut();
        var result = await sut.Controller.Create(Req(Guid.NewGuid(), (TestIds.Borsch, 0)), CancellationToken.None);
        Assert.Equal(400, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Create_unavailable_dish_returns_409_no_notification()
    {
        using var sut = new Sut();
        var result = await sut.Controller.Create(Req(Guid.NewGuid(), (TestIds.Unavailable, 1)), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Create_stoplisted_dish_returns_409_no_notification()
    {
        using var sut = new Sut();
        var result = await sut.Controller.Create(Req(Guid.NewGuid(), (TestIds.Stopped, 1)), CancellationToken.None);
        Assert.Equal(409, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Create_unknown_table_returns_404()
    {
        using var sut = new Sut();
        var req = new CreateOrderRequest(Guid.NewGuid(), "999", (short)2,
            new[] { new CreateOrderItemRequest(TestIds.Borsch, 1, null, null, null) });
        var result = await sut.Controller.Create(req, CancellationToken.None);
        Assert.Equal(404, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }

    [Fact]
    public async Task Create_unknown_dish_returns_404()
    {
        using var sut = new Sut();
        var result = await sut.Controller.Create(Req(Guid.NewGuid(), (Guid.NewGuid(), 1)), CancellationToken.None);
        Assert.Equal(404, result.Status());
        Assert.False(sut.Client.AnyNotifications);
    }
}
