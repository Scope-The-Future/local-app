using System.ComponentModel.DataAnnotations;
using Restaurant.Domain.Validation;

namespace Restaurant.Domain;

public class Dish
{
    public Guid DishId { get; set; }

    [MaxLength(16)] public string Code { get; set; } = null!;
    [MaxLength(120)] public string Name { get; set; } = null!;
    [MaxLength(120)] public string? NameEn { get; set; }
    [MaxLength(300)] public string? Description { get; set; }
    public MenuItemType ItemType { get; set; } = MenuItemType.Dish;
    [MaxLength(60)] public string Category { get; set; } = null!;
    public Station Station { get; set; } = Station.Kitchen;
    public PublicationStatus Status { get; set; } = PublicationStatus.Draft;

    [Positive] public decimal BasePrice { get; set; }
    public VatRate VatRate { get; set; } = VatRate.None;
    public PaymentSubject PaymentSubject { get; set; } = PaymentSubject.Commodity;

    [Validation.AllowedValues(0, 18)] public int AgeRestriction { get; set; } = 0;
    public decimal? AbvPercent { get; set; }
    public int? CookTimeMin { get; set; }
    [MaxLength(255)] public string? ImageKey { get; set; }
    public List<string> Allergens { get; set; } = new();
    public List<string> MayContain { get; set; } = new();
    public List<string> Additives { get; set; } = new();
    public bool ContainsGmo { get; set; }
    public bool IsChildrenMenu { get; set; }
    public bool CanDeliver { get; set; } = true;
    public List<string> Tags { get; set; } = new();
    public int Version { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<Recipe> Recipes { get; set; } = new();
    public MenuOverride? MenuOverride { get; set; }
    public List<DishModifierGroup> DishModifierGroups { get; set; } = new();
}
