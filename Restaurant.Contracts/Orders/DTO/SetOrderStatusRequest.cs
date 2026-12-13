using Restaurant.Domain;

namespace Restaurant.Contracts.Orders.DTO;

public sealed record SetOrderStatusRequest(
    OrderStatus Status,
    Guid? OperationId = null);