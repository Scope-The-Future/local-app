using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class StopList
{
    public Guid MenuItemId { get; set; }

    [MaxLength(500)] public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; } 

    public Dish MenuItem { get; set; } = null!;
}