using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class PreparationStation
{
    public short Id { get; set; }

    [MaxLength(32)] public string Code { get; set; } = null!;
    [MaxLength(60)] public string Name { get; set; } = null!;
}