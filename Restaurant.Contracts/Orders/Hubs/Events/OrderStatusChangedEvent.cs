using Restaurant.Domain;

namespace Restaurant.Contracts.Orders.Hubs.Events;

public sealed record OrderStatusChangedEvent(
    Guid OrderId,
    OrderStatus OldStatus,
    OrderStatus NewStatus,
    DateTime AtUtc);