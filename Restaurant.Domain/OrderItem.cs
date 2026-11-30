using Restaurant.Domain.Validation;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class OrderItem
{
    public Guid OrderItemId { get; set; }
    public Guid OrderId { get; set; }
    public Guid DishId { get; set; }

    [MaxLength(120)] public string DishName { get; set; } = null!;
    [Range(1, int.MaxValue)] public int Quantity { get; set; }
    [NonNegative] public decimal UnitPrice { get; set; }
    [NonNegative] public decimal LineTotal { get; set; }
    [MaxLength(500)] public string? Comment { get; set; }

    public Order Order { get; set; } = null!;
    public Dish Dish { get; set; } = null!;
    public List<OrderItemModifier> Modifiers { get; set; } = new();
}
