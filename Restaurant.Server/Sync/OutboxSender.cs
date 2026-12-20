using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Restaurant.Domain;
using Restaurant.Gateway.V1;
using Restaurant.Infrastructure.Persistence;

using OutboxEvent = Restaurant.Domain.OutboxEvent;

namespace Restaurant.Server.Sync;

public sealed class OutboxSender : BackgroundService
{
    private static readonly JsonSerializerOptions Snake =
        new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly IServiceScopeFactory _scopes;
    private readonly SyncOptions _opt;
    private readonly SyncState _state;
    private readonly GatewayConnection _ws;
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<OutboxSender> _log;

    public OutboxSender(
        IServiceScopeFactory scopes,
        IOptions<SyncOptions> opt,
        SyncState state,
        GatewayConnection ws,
        IHttpClientFactory httpFactory,
        ILogger<OutboxSender> log)
    {
        _scopes = scopes;
        _opt = opt.Value;
        _state = state;
        _ws = ws;
        _httpFactory = httpFactory;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _log.LogInformation("OutboxSender started (interval={s}s, batch={n})",
            _opt.SyncIntervalSec, _opt.BatchSize);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await SendOnceAsync(ct);
                await UpdateCountsAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _log.LogError(ex, "OutboxSender loop error");
            }

            try { await Task.Delay(TimeSpan.FromSeconds(_opt.SyncIntervalSec), ct); }
            catch (OperationCanceledException) { break; }
        }

        _log.LogInformation("OutboxSender stopped");
    }

    private async Task SendOnceAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var point = await db.Points.AsNoTracking().FirstOrDefaultAsync(ct);
        if (point is null || !point.IsActive)
        {
            _state.SetLastSendError("point_not_configured");
            return;
        }
        if (string.IsNullOrWhiteSpace(point.FleetSyncBaseUrl) || string.IsNullOrWhiteSpace(point.PointToken))
        {
            _state.SetLastSendError("fleet_base_url_or_token_missing");
            return;
        }

        var now = DateTime.UtcNow;
        var batch = await db.OutboxEvents
            .Where(e => e.Status == OutboxStatus.Pending
                        && (e.NextAttemptAt == null || e.NextAttemptAt <= now))
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.OutboxEventId)
            .Take(_opt.BatchSize)
            .ToListAsync(ct);

        if (batch.Count == 0)
        {
            _state.SetLastSendError(null);
            return;
        }

        var body = new
        {
            point_id = point.PointId,
            events = batch.Select(e => new
            {
                event_id = e.OutboxEventId,
                type = e.Type,
                occurred_at = FormatUtc(e.OccurredAt),
                data = JsonNode.Parse(e.DataJson) ?? JsonValue.Create("")
            }).ToArray()
        };

        var http = _httpFactory.CreateClient("fleet");
        var url = point.FleetSyncBaseUrl!.TrimEnd('/') + "/api/v1/outbox";

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body, options: Snake)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", point.PointToken);

        HttpResponseMessage? resp;
        try { resp = await http.SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ScheduleRetry(batch, ex.Message);
            await db.SaveChangesAsync(ct);
            _state.SetLastSendError($"network:{ex.Message}");
            _log.LogWarning("Outbox send failed (network): {Err}", ex.Message);
            return;
        }

        if (resp.StatusCode != System.Net.HttpStatusCode.OK)
        {
            var errBody = await resp.Content.ReadAsStringAsync(ct);
            await HandleHttpErrorAsync(batch, resp.StatusCode, errBody, db, ct);
            return;
        }

        var parsed = await resp.Content.ReadFromJsonAsync<OutboxResponse>(Snake, ct);
        if (parsed is null)
        {
            ScheduleRetry(batch, "empty_response");
            await db.SaveChangesAsync(ct);
            _state.SetLastSendError("empty_response");
            return;
        }

        var byId = parsed.Results.ToDictionary(r => r.EventId);
        foreach (var e in batch)
        {
            if (!byId.TryGetValue(e.OutboxEventId, out var r)) continue; // нет в ответе — остаётся Pending
            if (r.Status is "accepted" or "duplicate")
            {
                e.Status = OutboxStatus.Sent;
                e.SentAt = DateTime.UtcNow;
                e.LastError = null;
            }
            else if (r.Status == "rejected")
            {
                e.Status = OutboxStatus.Failed;
                e.LastError = r.ErrorCode ?? "rejected";
                _log.LogWarning("Event {Id} rejected by gateway: {Code}", e.OutboxEventId, e.LastError);
            }
            // иначе (unknown status) — оставляем Pending
        }

        await db.SaveChangesAsync(ct);
        _state.SetLastSendError(null);

        // Подсказка шлюзу по WS: «есть ещё события»
        var remaining = await db.OutboxEvents.CountAsync(e => e.Status == OutboxStatus.Pending, ct);
        if (remaining > 0)
        {
            try
            {
                await _ws.SendFrameAsync(
                    new Frame { OutboxReady = new OutboxReady { Count = (uint)Math.Min(remaining, int.MaxValue) } },
                    ct);
            }
            catch { /* подсказка — не доставка, потеря не критична */ }
        }
    }

    private async Task HandleHttpErrorAsync(
        List<OutboxEvent> batch,
        System.Net.HttpStatusCode status,
        string errBody,
        AppDbContext db,
        CancellationToken ct)
    {
        var code = $"http_{(int)status}";
        string? extractErrCode = null;
        try
        {
            using var doc = JsonDocument.Parse(errBody);
            if (doc.RootElement.TryGetProperty("error_code", out var ec))
                extractErrCode = ec.GetString();
        }
        catch { /* not JSON */ }

        switch (status)
        {
            case System.Net.HttpStatusCode.BadRequest:
            case System.Net.HttpStatusCode.Unauthorized:
            case System.Net.HttpStatusCode.Forbidden:
            case System.Net.HttpStatusCode.RequestEntityTooLarge:
                // Конфигурация/токен/тело — повторы не помогут. Failed.
                foreach (var e in batch)
                {
                    e.Status = OutboxStatus.Failed;
                    e.LastError = extractErrCode ?? code;
                }
                _log.LogError("Outbox send failed permanently: {Status} {Code} {Body}",
                    (int)status, extractErrCode, errBody);
                break;

            case System.Net.HttpStatusCode.Conflict:
            case System.Net.HttpStatusCode.ServiceUnavailable:
            default:
                // retry всего пакета
                ScheduleRetry(batch, extractErrCode ?? code);
                _log.LogWarning("Outbox send failed (retrying): {Status} {Code}", (int)status, extractErrCode);
                break;
        }

        await db.SaveChangesAsync(ct);
        _state.SetLastSendError($"{code}:{extractErrCode}");
    }

    private static void ScheduleRetry(List<OutboxEvent> batch, string reason)
    {
        var delay = RetryDelay(batch.Max(e => e.Attempts));
        var next = DateTime.UtcNow + delay;
        foreach (var e in batch)
        {
            e.Attempts += 1;
            e.NextAttemptAt = next;
            e.LastError = reason;
        }
    }

    private static TimeSpan RetryDelay(int attempts) => attempts switch
    {
        0 => TimeSpan.FromSeconds(5),
        1 => TimeSpan.FromSeconds(15),
        2 => TimeSpan.FromMinutes(1),
        _ => TimeSpan.FromMinutes(5),
    };

    private async Task UpdateCountsAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pending = await db.OutboxEvents.CountAsync(e => e.Status == OutboxStatus.Pending, ct);
        var sent = await db.OutboxEvents.CountAsync(e => e.Status == OutboxStatus.Sent, ct);
        var failed = await db.OutboxEvents.CountAsync(e => e.Status == OutboxStatus.Failed, ct);
        _state.SetOutboxCounts(pending, sent, failed);
    }

    private static string FormatUtc(DateTime dt)
    {
        if (dt.Kind != DateTimeKind.Utc) dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return dt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
    }

    private sealed record OutboxResult(Guid EventId, string Status, string? ErrorCode);
    private sealed record OutboxResponse(List<OutboxResult> Results);
}