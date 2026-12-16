namespace Restaurant.Contracts.Menu.DTO;

public sealed record StopListItemDto(
    Guid MenuItemId,
    string DishName,
    string DishCode,
    string? Reason,
    DateTime CreatedAt,
    Guid CreatedBy);