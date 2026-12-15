using Restaurant.Contracts.Orders.DTO;
namespace Restaurant.Contracts.Orders.Hubs.Events;

public sealed record OrderItemsAddedEvent(
    Guid OrderId,
    IReadOnlyList<OrderItemDto> AddedItems,
    decimal TotalAmount,
    DateTime AtUtc);