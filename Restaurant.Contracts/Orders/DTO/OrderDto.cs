using Restaurant.Domain;
namespace Restaurant.Contracts.Orders.DTO;

public sealed record OrderDto(
    Guid OrderId,
    int Number,                             // человекочитаемый номер на точке
    string? TableNumber,                    // из RestaurantTable.Number; null = навынос/онлайн
    Guid? TableId,
    short? Covers,
    OrderSource Source,
    OrderStatus Status,
    Guid? CreatedBy,                        // официант; null для онлайн
    decimal TotalAmount,                    // денормализованная сумма по непогашенным позициям
    Guid OperationId,                       // идемпотентный ключ создания
    DateTime CreatedAt,
    DateTime? ClosedAt,                     // заполняется при Paid и при Cancelled
    string? CancelReason,
    IReadOnlyList<OrderItemDto> Items);