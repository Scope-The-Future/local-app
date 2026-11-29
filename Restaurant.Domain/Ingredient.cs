using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class Ingredient
{
    public Guid IngredientId { get; set; }

    [MaxLength(100)] public string Name { get; set; } = null!;
    public IngredientKind Kind { get; set; } = IngredientKind.Raw;
    public Unit Unit { get; set; } = Unit.Gram;
    public List<string> Allergens { get; set; } = new();
    public bool ContainsGmo { get; set; }
    public decimal? ProteinPer100 { get; set; }
    public decimal? FatPer100 { get; set; }
    public decimal? CarbsPer100 { get; set; }
    public decimal? KcalPer100 { get; set; }
    public int Version { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<RecipeLine> RecipeLines { get; set; } = new();
}
