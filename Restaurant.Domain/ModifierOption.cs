using Restaurant.Domain.Validation;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class ModifierOption
{
    public Guid ModifierOptionId { get; set; }
    public Guid ModifierGroupId { get; set; }

    [MaxLength(100)] public string Name { get; set; } = null!;
    [NonNegative] public decimal PriceDelta { get; set; }
    public List<string> AddsAllergens { get; set; } = new();

    public ModifierGroup Group { get; set; } = null!;
}
