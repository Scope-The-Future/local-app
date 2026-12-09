using Restaurant.Domain;

namespace Restaurant.Contracts.Menu.DTO;

public sealed record ModifierGroupDto(
    Guid ModifierGroupId,
    string Name,
    int MinSelect,
    int MaxSelect,
    IReadOnlyList<ModifierOptionDto> Options
);
