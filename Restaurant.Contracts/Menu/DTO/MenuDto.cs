using Restaurant.Domain;
namespace Restaurant.Contracts.Menu.DTO;
public sealed record MenuDto(
    Guid MenuId,
    string Name,
    int Version,
    PublicationStatus Status,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string Currency,
    IReadOnlyList<DishFullDto> Dishes,
    IReadOnlyList<ModifierGroupDto> ModifierGroups
);
