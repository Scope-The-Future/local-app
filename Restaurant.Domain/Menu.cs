using Restaurant.Domain.Validation;
using System.ComponentModel.DataAnnotations;
namespace Restaurant.Domain;

public class Menu
{
    public Guid MenuId { get; set; }

    [MaxLength(100)] public string Name { get; set; } = null!;
    public int Version { get; set; }
    public PublicationStatus Status { get; set; } = PublicationStatus.Draft;
    public DateOnly EffectiveFrom { get; set; }

    [CompareProperty(nameof(EffectiveFrom), Comparison.GreaterThanOrEqual)]
    public DateOnly? EffectiveTo { get; set; }

    [MaxLength(3)] public string Currency { get; set; } = "RUB";
    [MaxLength(255)] public string? Website { get; set; }
    [MaxLength(255)] public string? ClaimsContact { get; set; }
    [MaxLength(255)] public string? SupervisoryBody { get; set; }
}
