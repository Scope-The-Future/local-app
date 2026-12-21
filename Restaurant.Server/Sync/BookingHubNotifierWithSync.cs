using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Domain;
using Restaurant.Gateway.V1;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Server.Hubs;
using System.Text.Json;
using System.Text.Json.Serialization;

using OutboxEvent = Restaurant.Domain.OutboxEvent;

namespace Restaurant.Server.Sync;

public sealed class BookingHubNotifierWithSync : IBookingHubNotifier
{
    private readonly IBookingHubNotifier _inner;
    private readonly IServiceScopeFactory _scopes;
    private readonly GatewayConnection _ws;
    private readonly ILogger<BookingHubNotifierWithSync> _log;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // DataJson читается в БД/логах человеком: кириллица без \uXXXX-экранирования
        // (JSON-парсеры обеих сторон понимают и экранированное, но отладка важнее).
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public BookingHubNotifierWithSync(
        IBookingHubNotifier inner,
        IServiceScopeFactory scopes,
        GatewayConnection ws,
        ILogger<BookingHubNotifierWithSync> log)
    {
        _inner = inner;
        _scopes = scopes;
        _ws = ws;
        _log = log;
    }

    public async Task NotifyTableStatusChangedAsync(
        string tableNumber, TableOverviewDto table, DateTime atUtc,
        CancellationToken ct = default)
    {
        await _inner.NotifyTableStatusChangedAsync(tableNumber, table, atUtc, ct);

        // 1) Дубль в облако через outbox (каноничная доставка).
        // Тип «table.status_changed» и payload-схема зеркалит то, что шлюз публикует
        // для того же WS-кадра (gateway-ws _receive_table_status_changed) — booking-service
        // этот тип игнорирует (живёт для карты стола сайта/аналитики).
        // ВАЖНО: раньше сюда писался «reservation.status_changed» с таблицей-стола —
        // booking-service такие события молча отбрасывал (нет reservation_id/new_status).
        var data = new
        {
            table_number = tableNumber,
            occupancy = table.Occupancy.ToString().ToLowerInvariant(),
            active_reservation_id = table.ActiveReservation?.ReservationId,
            active_reservation_status = table.ActiveReservation?.Status.ToString().ToLowerInvariant(),
            at = FormatUtc(atUtc)
        };
        await EnqueueOutboxAsync("table.status_changed", data, ct);

        // 2) Low-latency WS-пуш состояния стола (карта стола на сайте).
        await PushTableStatusChangedAsync(tableNumber, table, atUtc, ct);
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

    public async Task NotifyReservationStatusChangedAsync(
        Guid reservationId, string tableNumber,
        ReservationStatus? oldStatus, ReservationStatus newStatus,
        string? reason, DateTime atUtc,
        CancellationToken ct = default)
    {
        await _inner.NotifyReservationStatusChangedAsync(
            reservationId, tableNumber, oldStatus, newStatus, reason, atUtc, ct);

        // 1) Каноничная доставка: полная схема контракта booking-service
        // (handle_point_event): reservation_id + new_status обязательны;
        // old_status/reason/at — история и причина отмены на сайте.
        var data = new
        {
            reservation_id = reservationId,
            table_number = tableNumber,
            // null (не пишется) = бронь создана; booking-service old_status опционален.
            old_status = oldStatus?.ToString().ToLowerInvariant(),
            new_status = newStatus.ToString().ToLowerInvariant(),
            reason,
            at = FormatUtc(atUtc)
        };
        await EnqueueOutboxAsync("reservation.status_changed", data, ct);

        // 2) Low-latency WS-пуш (шлюз публикует его как «reservation.status_changed»).
        await PushReservationStatusChangedAsync(
            reservationId, tableNumber, oldStatus, newStatus, reason, atUtc, ct);
    }

    // хелперы

    // WS-пуш состояния стола шлюзу. Отказ пуша НЕ валит локальную нотификацию — durability
    // гарантирует outbox-событие выше.
    private async Task PushTableStatusChangedAsync(
        string tableNumber, TableOverviewDto table, DateTime atUtc, CancellationToken ct)
    {
        try
        {
            var pointId = await LoadPointIdAsync(ct);
            if (pointId is null) return;

            await _ws.SendFrameAsync(new Frame
            {
                TableStatusChanged = new TableStatusChanged
                {
                    EventId = Guid.CreateVersion7().ToString(),
                    TableNumber = tableNumber,
                    Occupancy = table.Occupancy.ToString().ToLowerInvariant(),
                    ActiveReservationId = table.ActiveReservation?.ReservationId.ToString() ?? "",
                    ActiveReservationStatus = table.ActiveReservation?.Status.ToString().ToLowerInvariant() ?? "",
                    AtUnixMs = new DateTimeOffset(atUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                    PointId = pointId.ToString()
                }
            }, ct);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "WS push TableStatusChanged failed (outbox covers durability)");
        }
    }

    // WS-пуш статуса брони шлюзу (ReservationStatusChanged; шлюз публикует его в MQ как
    // «reservation.status_changed» для booking-service). Отказ пуша не валит нотификацию —
    // durability покрывает outbox-событие выше.
    private async Task PushReservationStatusChangedAsync(
        Guid reservationId, string tableNumber,
        ReservationStatus? oldStatus, ReservationStatus newStatus,
        string? reason, DateTime atUtc, CancellationToken ct)
    {
        try
        {
            var pointId = await LoadPointIdAsync(ct);
            if (pointId is null) return;

            await _ws.SendFrameAsync(new Frame
            {
                ReservationStatusChanged = new ReservationStatusChanged
                {
                    EventId = Guid.CreateVersion7().ToString(),
                    ReservationId = reservationId.ToString(),
                    TableNumber = tableNumber,
                    // old_status = "" означает «бронь создана» (контракт gateway_ws.proto).
                    OldStatus = oldStatus?.ToString().ToLowerInvariant() ?? "",
                    NewStatus = newStatus.ToString().ToLowerInvariant(),
                    Reason = reason ?? "",
                    AtUnixMs = new DateTimeOffset(atUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                    PointId = pointId.ToString()
                }
            }, ct);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "WS push ReservationStatusChanged failed (outbox covers durability)");
        }
    }

    private async Task<Guid?> LoadPointIdAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Points.AsNoTracking().Select(p => (Guid?)p.PointId).FirstOrDefaultAsync(ct);
    }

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
