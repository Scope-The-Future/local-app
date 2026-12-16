namespace Restaurant.Contracts.Menu.DTO;

public sealed record CreateModifierOptionRequest(
    Guid OperationId,
    string Name,
    decimal PriceDelta,
    IReadOnlyList<string> AddsAllergens);