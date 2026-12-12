using Restaurant.Domain;

namespace Restaurant.Mobile.WaiterApp.Services;

public interface ICartService
{
    IReadOnlyList<OrderItem> Items { get; }

    /// <summary>
    /// Создать OrderItem для блюда и положить в корзину. Возвращает созданную позицию —
    /// её OrderItemId нужен будущей странице корзины для Remove/SetQty
    /// </summary>
    OrderItem Add(Guid menuItemId, Station station, decimal unitPrice, int qty, int? course, short? seat, string? notes, string? dishName);

    /// <summary>Удалить позицию по OrderItemId. true — если позиция была</summary>
    bool Remove(Guid orderItemId);

    /// <summary>Изменить количество позиции. true — если позиция найдена</summary>
    bool SetQty(Guid orderItemId, int qty);
}