using Restaurant.Domain;
using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Contracts.Menu.DTO;

public sealed record IngredientDto(
    Guid IngredientId,
    string Name,
    IngredientKind Kind,
    Unit Unit,
    IReadOnlyList<string> Allergens,
    bool ContainsGmo,
    decimal? ProteinPer100,
    decimal? FatPer100,
    decimal? CarbsPer100,
    decimal? KcalPer100,
    int Version,
    DateTime UpdatedAt);
