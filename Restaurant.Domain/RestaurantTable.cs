using Restaurant.Domain.Validation;
using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class RestaurantTable
{
    public Guid RestaurantTableId { get; set; }

    [MaxLength(16)] public string Number { get; set; } = null!;
    [Positive] public int Capacity { get; set; }
    public int Version { get; set; }
    public DateTime UpdatedAt { get; set; }
}
