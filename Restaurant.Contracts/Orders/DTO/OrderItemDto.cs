using Restaurant.Domain;
namespace Restaurant.Contracts.Orders.DTO;

public sealed record OrderItemDto(
    Guid OrderItemId,
    Guid OrderId,
    Guid MenuItemId,
    string MenuItemName,                    // DishName ?? Dish.Name
    short StationId,                        // снапшот PreparationStation.Id
    string StationCode,                     // 'kitchen' | 'bar' | 'pastry' — для дисплея
    decimal UnitPrice,                      // снапшот цены за единицу
    int Qty,
    int? Course,
    short? Seat,
    string? Notes,
    OrderItemStatus Status,
    DateTime? AcceptedAt,                   // -> InProgress (станция взяла в работу)
    DateTime? ReadyAt,                      // -> Ready
    DateTime? ServedAt,                     // -> Served (подача)
    DateTime? CancelledAt,                  // -> Cancelled (аудит)
    string? CancelReason,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    Guid? OperationId);