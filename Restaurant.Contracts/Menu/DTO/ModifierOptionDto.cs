using Restaurant.Domain;

namespace Restaurant.Contracts.Menu.DTO;

public sealed record ModifierOptionDto(
    Guid ModifierOptionId,
    string Name,
    decimal PriceDelta,
    IReadOnlyList<string> AddsAllergens
);