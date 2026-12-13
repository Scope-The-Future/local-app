using Restaurant.Domain;
namespace Restaurant.Contracts.Orders.DTO;

public sealed record SetOrderItemStatusRequest(
    OrderItemStatus Status,
    Guid? OperationId = null);