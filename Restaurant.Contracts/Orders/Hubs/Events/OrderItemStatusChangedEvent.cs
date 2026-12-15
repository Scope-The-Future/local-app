using Restaurant.Domain;
namespace Restaurant.Contracts.Orders.Hubs.Events;

public sealed record OrderItemStatusChangedEvent(
    Guid OrderId,
    Guid ItemId,
    OrderItemStatus OldStatus,
    OrderItemStatus NewStatus,
    DateTime AtUtc);