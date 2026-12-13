using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;

namespace Restaurant.Server.Hubs;

public interface IOrderHubNotifier
{
    /// <summary>Статус позиции изменился</summary>
    Task NotifyItemStatusChangedAsync(
        Guid orderId,
        Guid itemId,
        OrderItemStatus oldStatus,
        OrderItemStatus newStatus,
        DateTime atUtc,
        CancellationToken ct = default);

    /// <summary>Статус заказа изменился</summary>
    Task NotifyOrderStatusChangedAsync(
        Guid orderId,
        OrderStatus oldStatus,
        OrderStatus newStatus,
        DateTime atUtc,
        CancellationToken ct = default);

    /// <summary>В заказ добавлены позиции (TotalAmount — обновлённая сумма заказа)</summary>
    Task NotifyOrderItemsAddedAsync(
        Guid orderId,
        IReadOnlyList<OrderItemDto> addedItems,
        decimal totalAmount,
        DateTime atUtc,
        CancellationToken ct = default);

    /// <summary>Заказ создан (полный OrderDto — клиент добавляет карточку без доп. GET).
    /// Отдельное событие от статусных: вызывается из Create-эндпоинта</summary>
    Task NotifyOrderCreatedAsync(
        Guid orderId,
        OrderDto order,
        DateTime atUtc,
        CancellationToken ct = default);

    /// <summary>Заказ отменён (полный OrderDto в отменённом состоянии + Reason).
    /// Отдельное событие от статусных: вызывается из CancelOrder-эндпоинта</summary>
    Task NotifyOrderCancelledAsync(
        Guid orderId,
        OrderDto order,
        string? reason,
        DateTime atUtc,
        CancellationToken ct = default);
}