using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;
using Restaurant.Mobile.WaiterApp.Models;

namespace Restaurant.Mobile.WaiterApp.Services;

/// <summary>
/// Заглушка корзины. Копит dishId+qty и пишет в Debug, чтобы кнопка «+»
/// демонстрировала, что нажатие срабатывает. Реальная логика — позже.
/// </summary>
internal sealed class CartService : ICartService
{
    private readonly List<CartLine> _items = new();

    public IReadOnlyList<CartLine> Items => _items;

    public CartLine Add(Guid menuItemId, string dishName, decimal displayPrice, int qty, int? course, short? seat, string? notes)
    {
        var line = new CartLine(
            LineId: Guid.CreateVersion7(),
            MenuItemId: menuItemId,
            DishName: dishName,
            DisplayPrice: displayPrice,
            Qty: Math.Max(1, qty),
            Course: course,
            Seat: seat,
            Notes: notes);

        _items.Add(line);
        return line;
    }

    public bool Remove(Guid lineId)
    {
        int n = _items.RemoveAll(i => i.LineId == lineId);
        return n > 0;
    }

    public bool SetQty(Guid lineId, int qty)
    {
        if (qty < 1)
            return false;

        var idx = _items.FindIndex(i => i.LineId == lineId);
        if (idx < 0)
            return false;

        _items[idx] = _items[idx] with { Qty = qty };
        return true;
    }

    public void Clear() => _items.Clear();

    public CreateOrderRequest BuildCreateRequest(Guid operationId, string tableNumber, short? covers)
        => new(
            OperationId: operationId,
            TableNumber: string.IsNullOrWhiteSpace(tableNumber) ? null : tableNumber.Trim(),
            Covers: covers,
            Items: _items.Select(l => new CreateOrderItemRequest(
                l.MenuItemId, l.Qty, l.Course, l.Seat, l.Notes)).ToList());
}