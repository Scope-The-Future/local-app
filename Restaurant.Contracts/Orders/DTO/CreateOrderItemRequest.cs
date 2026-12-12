namespace Restaurant.Contracts.Orders.DTO;

public sealed record CreateOrderItemRequest(
    Guid MenuItemId,
    int Qty,
    int? Course,
    short? Seat,
    string? Notes);
