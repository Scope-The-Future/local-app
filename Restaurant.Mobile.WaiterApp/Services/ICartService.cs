using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;
using Restaurant.Mobile.WaiterApp.Models;

namespace Restaurant.Mobile.WaiterApp.Services;

public interface ICartService
{
    IReadOnlyList<CartLine> Items { get; }

    /// <summary>
    /// Положить блюдо в корзину. Только UI-данные + MenuItemId
    /// </summary>
    CartLine Add(Guid menuItemId, string dishName, decimal displayPrice, int qty, int? course, short? seat, string? notes);

    /// <summary>Удалить строку по LineId. true — если строка была</summary>
    bool Remove(Guid lineId);

    /// <summary>Изменить количество строки. true — если строка найдена</summary>
    bool SetQty(Guid lineId, int qty);

    /// <summary>Очистить корзину (после успешной отправки заказа)</summary>
    void Clear();

    /// <summary>
    /// Собрать идемпотентный CreateOrderRequest из текущей корзины
    /// </summary>
    CreateOrderRequest BuildCreateRequest(Guid operationId, string tableNumber, short? covers);
}