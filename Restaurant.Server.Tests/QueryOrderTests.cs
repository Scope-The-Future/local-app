using Restaurant.Domain;
using Restaurant.Contracts.Orders.DTO;


namespace Restaurant.Server.Tests;

public class QueryOrderTests
{
    [Fact]
    public async Task List_returns_all_sorted_by_created_desc()
    {
        using var sut = new Sut();
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, createdAt: t0);
        sut.SeedOrderWithItem(TestIds.Coffee, 2, 150m, 1, createdAt: t0.AddHours(1));

        var result = await sut.Controller.List(null, null, CancellationToken.None);

        Assert.Equal(200, result.Status());
        var list = result.Get<IReadOnlyList<OrderSummaryDto>>();
        Assert.Equal(2, list.Count);
        Assert.Equal(t0.AddHours(1), list[0].CreatedAt);   // newer first (OrderByDescending)
        Assert.Equal(t0, list[1].CreatedAt);
    }

    [Fact]
    public async Task List_filters_by_status()
    {
        using var sut = new Sut();
        sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, orderStatus: OrderStatus.Accepted);
        sut.SeedOrderWithItem(TestIds.Coffee, 2, 150m, 1, orderStatus: OrderStatus.Cooking);

        var cooking = await sut.Controller.List(OrderStatus.Cooking, null, CancellationToken.None);
        var list = cooking.Get<IReadOnlyList<OrderSummaryDto>>();
        Assert.Single(list);
        Assert.Equal(OrderStatus.Cooking, list[0].Status);
    }

    [Fact]
    public async Task List_filters_by_source()
    {
        using var sut = new Sut();
        sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);   // Hall
        sut.SeedOrderWithItem(TestIds.Coffee, 2, 150m, 1);   // Hall

        var hall = await sut.Controller.List(null, OrderSource.Hall, CancellationToken.None);
        var online = await sut.Controller.List(null, OrderSource.Online, CancellationToken.None);

        Assert.Equal(2, hall.Get<IReadOnlyList<OrderSummaryDto>>().Count);
        Assert.Empty(online.Get<IReadOnlyList<OrderSummaryDto>>());
    }

    [Fact]
    public async Task GetById_existing_returns_full_order_with_items()
    {
        using var sut = new Sut();
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 2);

        var result = await sut.Controller.GetById(order.OrderId, CancellationToken.None);

        Assert.Equal(200, result.Status());
        var dto = result.Get<OrderDto>();
        Assert.Equal(order.OrderId, dto.OrderId);
        Assert.Equal(700m, dto.TotalAmount);
        Assert.Equal("Борщ", Assert.Single(dto.Items).MenuItemName);  // DishName=null → JOIN MenuItem.Name
        Assert.Equal("kitchen", Assert.Single(dto.Items).StationCode);
    }

    [Fact]
    public async Task GetById_missing_returns_404()
    {
        using var sut = new Sut();
        var result = await sut.Controller.GetById(Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(404, result.Status());
    }

    [Fact]
    public async Task GetItemById_existing_returns_single_item()
    {
        using var sut = new Sut();
        var (_, item) = sut.SeedOrderWithItem(TestIds.Coffee, 2, 150m, 1);

        var result = await sut.Controller.GetItemById(item.OrderItemId, CancellationToken.None);

        Assert.Equal(200, result.Status());
        var dto = result.Get<OrderItemDto>();
        Assert.Equal(item.OrderItemId, dto.OrderItemId);
        Assert.Equal("Эспрессо", dto.MenuItemName);
        Assert.Equal("bar", dto.StationCode);
    }

    [Fact]
    public async Task GetItemById_missing_returns_404()
    {
        using var sut = new Sut();
        var result = await sut.Controller.GetItemById(Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(404, result.Status());
    }
}
