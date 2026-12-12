namespace Restaurant.Contracts.Orders.DTO;

public sealed record CreateOrderRequest(
    Guid OperationId,
    string? TableNumber,
    short? Covers,
    IReadOnlyList<CreateOrderItemRequest> Items);
