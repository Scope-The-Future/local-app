using System.ComponentModel.DataAnnotations;

namespace Restaurant.Domain;

public sealed class IncomingUpdate
{
    public long IncomingUpdateId { get; set; }
    public long? UpdateId { get; set; }

    [MaxLength(32)]
    public string Kind { get; set; } = null!;

    public DateTime ReceivedAt { get; set; }

    public DateTime AppliedAt { get; set; }

    /// <summary>applied | duplicate | rejected</summary>
    [MaxLength(32)]
    public string Status { get; set; } = null!;

    [MaxLength(512)]
    public string? LastError { get; set; }
}