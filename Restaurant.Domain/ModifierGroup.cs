using Restaurant.Domain.Validation;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class ModifierGroup
{
    public Guid ModifierGroupId { get; set; }

    [MaxLength(100)] public string Name { get; set; } = null!;
    [NonNegative] public int MinSelect { get; set; }

    [Range(1, int.MaxValue)]
    [CompareProperty(nameof(MinSelect), Comparison.GreaterThanOrEqual)]
    public int MaxSelect { get; set; }

    public List<ModifierOption> Options { get; set; } = new();
    public List<DishModifierGroup> DishModifierGroups { get; set; } = new();
}
