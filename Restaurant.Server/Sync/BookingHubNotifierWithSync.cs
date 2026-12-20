using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Server.Hubs;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Server.Sync;

public sealed class BookingHubNotifierWithSync : IBookingHubNotifier
{
    private readonly IBookingHubNotifier _inner;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BookingHubNotifierWithSync> _log;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public BookingHubNotifierWithSync(
        IBookingHubNotifier inner,
        IServiceScopeFactory scopes,
        ILogger<BookingHubNotifierWithSync> log)
    {
        _inner = inner;
        _scopes = scopes;
        _log = log;
    }

    public async Task NotifyTableStatusChangedAsync(
        string tableNumber, TableOverviewDto table, DateTime atUtc,
        CancellationToken ct = default)
    {
        await _inner.NotifyTableStatusChangedAsync(tableNumber, table, atUtc, ct);

        // Состояние стола/брони сменилось — облако должно узнать (статус бронирования).
        var data = new
        {
            table_number = tableNumber,
            occupancy = table.Occupancy.ToString().ToLowerInvariant(),
            active_reservation_id = table.ActiveReservation?.ReservationId,
            active_reservation_status = table.ActiveReservation?.Status.ToString().ToLowerInvariant(),
            at = FormatUtc(atUtc)
        };
        await EnqueueOutboxAsync("reservation.status_changed", data, ct);
    }

    public Task NotifyTableCreatedAsync(
        string tableNumber, TableOverviewDto table, DateTime atUtc,
        CancellationToken ct = default)
        => _inner.NotifyTableCreatedAsync(tableNumber, table, atUtc, ct);

    public Task NotifyTableDeletedAsync(
        string tableNumber, DateTime atUtc,
        CancellationToken ct = default)
        => _inner.NotifyTableDeletedAsync(tableNumber, atUtc, ct);

    public Task NotifyTableCapacityChangedAsync(
        string tableNumber, TableOverviewDto table, DateTime atUtc,
        CancellationToken ct = default)
        => _inner.NotifyTableCapacityChangedAsync(tableNumber, table, atUtc, ct);

    private async Task EnqueueOutboxAsync(string type, object data, CancellationToken ct)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.OutboxEvents.Add(new OutboxEvent
            {
                OutboxEventId = Guid.CreateVersion7(),
                Type = type,
                DataJson = JsonSerializer.Serialize(data, Json),
                OccurredAt = DateTime.UtcNow,
                Status = OutboxStatus.Pending,
                Attempts = 0,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to enqueue outbox event {Type}", type);
        }
    }

    private static string FormatUtc(DateTime dt)
    {
        if (dt.Kind != DateTimeKind.Utc) dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return dt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
    }
}