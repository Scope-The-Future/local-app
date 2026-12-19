namespace Restaurant.Contracts.Menu.DTO;

public sealed record AddToStopListRequest(
    Guid MenuItemId,
    string? Reason = null);