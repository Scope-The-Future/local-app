using Restaurant.Contracts.Orders.DTO;

namespace Restaurant.Contracts.Orders.Hubs.Events;

public sealed record OrderCancelledEvent(
    Guid OrderId,
    OrderDto Order,
    string? Reason,
    DateTime AtUtc);