namespace Restaurant.Mobile.WaiterApp.Services;

/// <summary>
/// Заглушка корзины. Копит dishId+qty и пишет в Debug, чтобы кнопка «+»
/// демонстрировала, что нажатие срабатывает. Реальная логика — позже.
/// </summary>
internal sealed class CartService : ICartService
{
    private readonly List<(Guid DishId, int Qty)> _items = new();

    public void Add(Guid dishId, int qty)
    {
        _items.Add((dishId, qty));
    }
}