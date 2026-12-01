using Restaurant.Domain.Validation;

namespace Restaurant.Domain;

public class RecipeLine
{
    public Guid RecipeId { get; set; }
    public Guid IngredientId { get; set; }

    [Positive] public decimal Gross { get; set; }

    [Positive]
    [CompareProperty(nameof(Gross), Comparison.LessThanOrEqual)]
    public decimal Net { get; set; }

    public Unit Unit { get; set; } = Unit.Gram;

    public Recipe Recipe { get; set; } = null!;
    public Ingredient Ingredient { get; set; } = null!;
}
