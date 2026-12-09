using Restaurant.Domain;
namespace Restaurant.Contracts.Menu.DTO;

public sealed record DishFullDto(
    Guid DishId,
    string Code,
    string Name,
    string? NameEn,
    string? Description,
    MenuItemType ItemType,
    string Category,
    Station Station,
    PublicationStatus Status,
    decimal BasePrice,            // цена каталога (статичная)
    VatRate VatRate,
    PaymentSubject PaymentSubject,
    int AgeRestriction,           // 0 | 18
    decimal? AbvPercent,
    int? CookTimeMin,
    string? ImageKey,
    IReadOnlyList<string> Allergens,
    IReadOnlyList<string> MayContain,
    IReadOnlyList<string> Additives,
    IReadOnlyList<string> Tags,
    bool ContainsGmo,
    bool IsChildrenMenu,
    bool CanDeliver,
    int Version,
    DateTime UpdatedAt,
    IReadOnlyList<Guid> ModifierGroupIds
);