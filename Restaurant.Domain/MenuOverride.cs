namespace Restaurant.Domain;

public class MenuOverride
{
    public Guid DishId { get; set; }
    public decimal? LocalPrice { get; set; }
    public bool IsAvailable { get; set; } = true;
    public int Version { get; set; }
    public DateTime UpdatedAt { get; set; }

    public Dish Dish { get; set; } = null!;
}
