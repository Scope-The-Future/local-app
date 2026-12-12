using Restaurant.Domain;

namespace Restaurant.Contracts.Orders.DTO;

public sealed record OrderSummaryDto(
    Guid OrderId,
    int Number,
    string? TableNumber,
    Guid? TableId,
    short? Covers,
    OrderSource Source,
    OrderStatus Status,
    Guid? CreatedBy,
    decimal TotalAmount,
    Guid OperationId,
    DateTime CreatedAt,
    DateTime? ClosedAt,
    string? CancelReason,
    int ItemsCount);