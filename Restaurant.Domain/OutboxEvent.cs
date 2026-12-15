using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public sealed class OutboxEvent
{
    public Guid OutboxEventId { get; set; }

    [MaxLength(100)]
    public string Type { get; set; } = null!;

    /// <summary>JSON-объект (тело события data в контракте)</summary>
    public string DataJson { get; set; } = null!;

    public DateTime OccurredAt { get; set; }

    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;

    public int Attempts { get; set; }

    /// <summary>Когда следующая попытка (для Pending после ошибки сети)</summary>
    public DateTime? NextAttemptAt { get; set; }

    [MaxLength(512)]
    public string? LastError { get; set; }

    public DateTime? SentAt { get; set; }
}