using Restaurant.Domain;

namespace Restaurant.Contracts.Menu.DTO;

public sealed record CreateDishRequest(
    Guid OperationId,
    string Code,
    string Name,
    string? NameEn,
    string? Description,
    MenuItemType ItemType,
    string Category,
    Station Station,
    decimal BasePrice,
    VatRate VatRate,
    PaymentSubject PaymentSubject,
    int AgeRestriction,
    decimal? AbvPercent,
    int? CookTimeMin,
    IReadOnlyList<string> Allergens,
    IReadOnlyList<string> MayContain,
    IReadOnlyList<string> Additives,
    IReadOnlyList<string> Tags,
    bool ContainsGmo,
    bool IsChildrenMenu,
    bool CanDeliver,
    IReadOnlyList<Guid> ModifierGroupIds,
    IReadOnlyList<RecipeLineInput>? RecipeLines = null);


public sealed record RecipeLineInput(
    Guid IngredientId,
    decimal Gross,
    decimal Net,
    Unit Unit);