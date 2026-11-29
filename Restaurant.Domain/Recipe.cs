using Restaurant.Domain.Validation;

namespace Restaurant.Domain;

public class Recipe
{
    public Guid RecipeId { get; set; }
    public Guid DishId { get; set; }
    public int Version { get; set; }

    [Positive] public decimal Yield { get; set; }
    public Unit YieldUnit { get; set; } = Unit.Gram;
    public decimal? SemiFinishedYield { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Dish Dish { get; set; } = null!;
    public List<RecipeLine> RecipeLines { get; set; } = new();
}
