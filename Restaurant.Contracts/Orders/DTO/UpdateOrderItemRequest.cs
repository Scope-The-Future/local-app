namespace Restaurant.Contracts.Orders.DTO;
public sealed record UpdateOrderItemRequest(
    int? Qty,
    int? Course,
    short? Seat,
    string? Notes);