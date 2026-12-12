using Restaurant.Domain;

namespace Restaurant.Mobile.WaiterApp.Services;

/// <summary>
/// Заглушка корзины. Копит dishId+qty и пишет в Debug, чтобы кнопка «+»
/// демонстрировала, что нажатие срабатывает. Реальная логика — позже.
/// </summary>
internal sealed class CartService : ICartService
{
    private readonly List<OrderItem> _items = new();

    public IReadOnlyList<OrderItem> Items => _items;

    public OrderItem Add(Guid menuItemId, Station station, decimal unitPrice, int qty, int? course, short? seat, string? notes, string? dishName)
    {
        var item = new OrderItem
        {
            OrderItemId = Guid.CreateVersion7(),
            OrderId = Guid.Empty,
            MenuItemId = menuItemId,
            StationId = StationToId(station),
            DishName = dishName,
            UnitPrice = unitPrice,
            Qty = Math.Max(1, qty),
            Course = course,
            Seat = seat,
            Notes = notes,
            Status = OrderItemStatus.Accepted,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

        _items.Add(item);
        return item;
    }

    public bool Remove(Guid orderItemId)
    {
        int n = _items.RemoveAll(i => i.OrderItemId == orderItemId);
        return n > 0;
    }

    public bool SetQty(Guid orderItemId, int qty)
    {
        if (qty < 1)
            return false;

        var item = _items.FirstOrDefault(i => i.OrderItemId == orderItemId);
        if (item is null)
            return false;

        item.Qty = qty;
        item.UpdatedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Station (enum, DbCode kitchen/bar/pastry) → PreparationStation.Id (smallint 1/2/3).
    /// Cast (short)enum дал бы 0/1/2 — неверно; явный маппинг по сиду справочника станций.
    /// </summary>
    private static short StationToId(Station s) => s switch
    {
        Station.Kitchen => 1,
        Station.Bar => 2,
        Station.Pastry => 3,
        _ => 1,
    };
}