using Restaurant.Domain;

namespace Restaurant.Contracts.Menu.DTO;

public sealed record CreateIngredientRequest(
    Guid OperationId,
    string Name,
    IngredientKind Kind,
    Unit Unit,
    IReadOnlyList<string> Allergens,
    bool ContainsGmo,
    decimal? ProteinPer100,
    decimal? FatPer100,
    decimal? CarbsPer100,
    decimal? KcalPer100);