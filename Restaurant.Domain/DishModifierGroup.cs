using Restaurant.Domain.Validation;

namespace Restaurant.Domain;

public class DishModifierGroup
{
    public Guid DishId { get; set; }
    public Guid ModifierGroupId { get; set; }

    public Dish Dish { get; set; } = null!;
    public ModifierGroup ModifierGroup { get; set; } = null!;
}
