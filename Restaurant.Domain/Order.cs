using System.ComponentModel.DataAnnotations;
using Restaurant.Domain.Validation;

namespace Restaurant.Domain;

public class Order
{
    public Guid OrderId { get; set; }

    [MaxLength(16)] public string Number { get; set; } = null!;
    public Guid? TableId { get; set; }
    public OrderType Type { get; set; } = OrderType.DineIn;
    public OrderStatus Status { get; set; } = OrderStatus.New;

    [NonNegative] public decimal TotalAmount { get; set; }
    [NonNegative] public int ItemsCount { get; set; }
    [MaxLength(500)] public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    [CompareProperty(nameof(CreatedAt), Comparison.GreaterThanOrEqual)]
    public DateTime? ClosedAt { get; set; }

    public RestaurantTable? Table { get; set; }
    public List<OrderItem> Items { get; set; } = new();
}
