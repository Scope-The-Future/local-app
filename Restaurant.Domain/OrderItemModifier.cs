using Restaurant.Domain.Validation;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class OrderItemModifier
{
    public Guid OrderItemModifierId { get; set; }
    public Guid OrderItemId { get; set; }
    public Guid ModifierOptionId { get; set; }

    [MaxLength(100)] public string OptionName { get; set; } = null!;
    [NonNegative] public decimal PriceDelta { get; set; }
    [Range(1, int.MaxValue)] public int Quantity { get; set; } = 1;

    public OrderItem OrderItem { get; set; } = null!;
    public ModifierOption ModifierOption { get; set; } = null!;
}
