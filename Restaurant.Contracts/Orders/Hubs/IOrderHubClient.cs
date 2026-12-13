using Restaurant.Contracts.Orders.Hubs.Events;

namespace Restaurant.Contracts.Orders.Hubs;

public interface IOrderHubClient
{
    /// <summary>Статус позиции изменился (дисплей кухни / официант).</summary>
    Task OrderItemStatusChanged(OrderItemStatusChangedEvent e);

    /// <summary>Статус заказа изменился.</summary>
    Task OrderStatusChanged(OrderStatusChangedEvent e);

    /// <summary>В заказ добавлены позиции.</summary>
    Task OrderItemsAdded(OrderItemsAddedEvent e);

    /// <summary>Заказ создан (из POST /api/orders)</summary>
    Task OrderCreated(OrderCreatedEvent e);

    /// <summary>Заказ отменён (из POST /api/orders/{orderId}/cancel)</summary>
    Task OrderCancelled(OrderCancelledEvent e);
}