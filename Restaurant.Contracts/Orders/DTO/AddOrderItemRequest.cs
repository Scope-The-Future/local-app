
namespace Restaurant.Contracts.Orders.DTO;

public sealed record AddOrderItemRequest(
    Guid OperationId,
    CreateOrderItemRequest Item);