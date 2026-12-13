using Restaurant.Contracts.Orders.DTO;

namespace Restaurant.Contracts.Orders.Hubs.Events;

public sealed record OrderCreatedEvent(
    Guid OrderId,
    OrderDto Order,
    DateTime AtUtc);
