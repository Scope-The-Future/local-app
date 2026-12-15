using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public class TableReservation
{
    public Guid TableReservationId { get; set; }

    public Guid RestaurantTableId { get; set; }
    public RestaurantTable? Table { get; set; }

    public DateTime StartsAt { get; set; }      // UTC
    public DateTime EndsAt { get; set; }        // UTC = StartsAt + DurationMinutes
    public int DurationMinutes { get; set; }

    public ReservationStatus Status { get; set; } = ReservationStatus.Confirmed;

    [MaxLength(120)] public string? GuestName { get; set; }
    public int? GuestCount { get; set; }
    [MaxLength(40)] public string? Phone { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }

    /// <summary>Идемпотентный ключ создания брони (как OperationId у Order)</summary>
    public Guid OperationId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Момент перехода в терминальный статус (Cancelled/Completed/NoShow).</summary>
    public DateTime? EndedAt { get; set; }
    [MaxLength(500)] public string? CancelReason { get; set; }
}