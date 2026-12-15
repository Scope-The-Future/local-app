using Microsoft.AspNetCore.Mvc;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Server.Sync;
using Restaurant.Contracts.Point.DTO;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("debug")]
public sealed class DebugController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly SyncState _state;
    private readonly ILogger<DebugController> _log;
    private readonly IHostEnvironment _env;

    public DebugController(AppDbContext db, SyncState state, ILogger<DebugController> log, IHostEnvironment env)
    {
        _db = db;
        _state = state;
        _log = log;
        _env = env;
    }

    private bool IsDev() => _env.IsDevelopment();

    [HttpPost("outbox")]
    public async Task<IActionResult> CreateTestEvents(
        [FromQuery, Range(1, 1000)] int count = 1,
        CancellationToken ct = default)
    {
        if (!IsDev()) return NotFound();

        var point = await _db.Points.AsNoTracking().FirstOrDefaultAsync(ct);
        if (point is null)
            return NotFound(new { error_code = "point_not_found", message = "" });

        var runId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var items = new List<OutboxEvent>(count);
        for (var i = 0; i < count; i++)
        {
            items.Add(new OutboxEvent
            {
                OutboxEventId = Guid.CreateVersion7(),
                Type = "test.sync",
                OccurredAt = now.AddMilliseconds(i),
                DataJson = JsonSerializer.Serialize(new
                {
                    seq = i + 1,
                    run_id = runId,
                    point_id = point.PointId,
                    created_at = FormatUtc(now)
                }),
                Status = OutboxStatus.Pending,
                Attempts = 0,
                NextAttemptAt = null,
            });
        }

        await _db.OutboxEvents.AddRangeAsync(items, ct);
        await _db.SaveChangesAsync(ct);

        _log.LogInformation("Created {N} test events (run_id={Run})", count, runId);
        return Ok(new { created = count, run_id = runId });
    }

    [HttpGet("sync")]
    public async Task<IActionResult> GetSyncState(CancellationToken ct)
    {
        if (!IsDev()) return NotFound();

        var pending = await _db.OutboxEvents.CountAsync(e => e.Status == OutboxStatus.Pending, ct);
        var sent = await _db.OutboxEvents.CountAsync(e => e.Status == OutboxStatus.Sent, ct);
        var failed = await _db.OutboxEvents.CountAsync(e => e.Status == OutboxStatus.Failed, ct);
        var incoming = await _db.IncomingUpdates.CountAsync(ct);

        return Ok(new
        {
            socket = new
            {
                connected = _state.IsConnected,
                last_hello_ok = _state.LastHelloOk?.UtcDateTime,
                last_ping = _state.LastPing?.UtcDateTime,
                last_frame_received = _state.LastFrameReceived?.UtcDateTime,
                last_disconnect_reason = _state.LastDisconnectReason
            },
            outbox = new
            {
                pending,
                sent,
                failed,
                last_send_error = _state.LastSendError
            },
            incoming = new
            {
                total = incoming,
                applied = _state.IncomingApplied,
                duplicate = _state.IncomingDuplicate,
                rejected = _state.IncomingRejected
            }
        });
    }

    [HttpGet("point")]
    public async Task<IActionResult> GetPoint(CancellationToken ct)
    {
        if (!IsDev()) return NotFound();

        var p = await _db.Points.AsNoTracking().FirstOrDefaultAsync(ct);
        if (p is null) return NotFound();

        // Токены не отдаём — только флаг наличия.
        return Ok(new
        {
            point_id = p.PointId,
            code = p.Code,
            name = p.Name,
            is_active = p.IsActive,
            timezone = p.Timezone,
            gateway_ws_url = p.GatewayWsUrl,
            fleet_sync_base_url = p.FleetSyncBaseUrl,
            has_point_token = !string.IsNullOrWhiteSpace(p.PointToken),
            has_push_token = !string.IsNullOrWhiteSpace(p.PushToken)
        });
    }

    // PUT /debug/point — обновить конфигурацию точки в БД. Тело — только те поля, что меняем.
    // Это замена appsettings: URL шлюза и токены задаются здесь, после выдачи облаком.
    [HttpPut("point")]
    public async Task<IActionResult> UpdatePoint([FromBody] UpdatePointRequest req, CancellationToken ct)
    {
        if (!IsDev()) return NotFound();
        if (req is null) return BadRequest(new { error_code = "invalid_body", message = "" });

        var p = await _db.Points.FirstOrDefaultAsync(ct);
        if (p is null) return NotFound();

        if (req.GatewayWsUrl is not null) p.GatewayWsUrl = string.IsNullOrWhiteSpace(req.GatewayWsUrl) ? null : req.GatewayWsUrl;
        if (req.FleetSyncBaseUrl is not null) p.FleetSyncBaseUrl = string.IsNullOrWhiteSpace(req.FleetSyncBaseUrl) ? null : req.FleetSyncBaseUrl;
        if (req.PointToken is not null) p.PointToken = string.IsNullOrWhiteSpace(req.PointToken) ? null : req.PointToken;
        if (req.PushToken is not null) p.PushToken = string.IsNullOrWhiteSpace(req.PushToken) ? null : req.PushToken;
        if (req.IsActive.HasValue) p.IsActive = req.IsActive.Value;
        if (req.Code is not null) p.Code = req.Code;
        if (req.Name is not null) p.Name = req.Name;
        if (req.Timezone is not null) p.Timezone = req.Timezone;

        await _db.SaveChangesAsync(ct);
        _log.LogInformation("Point config updated: ws={Ws} fleet={Fleet} token={Tok} push={Push}",
            p.GatewayWsUrl, p.FleetSyncBaseUrl,
            !string.IsNullOrWhiteSpace(p.PointToken) ? "(set)" : "(empty)",
            !string.IsNullOrWhiteSpace(p.PushToken) ? "(set)" : "(empty)");

        return Ok(new
        {
            point_id = p.PointId,
            gateway_ws_url = p.GatewayWsUrl,
            fleet_sync_base_url = p.FleetSyncBaseUrl,
            is_active = p.IsActive,
            has_point_token = !string.IsNullOrWhiteSpace(p.PointToken),
            has_push_token = !string.IsNullOrWhiteSpace(p.PushToken)
        });
    }

    [HttpPost("replay")]
    public async Task<IActionResult> Replay([FromQuery] Guid id, CancellationToken ct)
    {
        if (!IsDev()) return NotFound();

        var ev = await _db.OutboxEvents.FirstOrDefaultAsync(e => e.OutboxEventId == id, ct);
        if (ev is null) return NotFound();

        ev.Status = OutboxStatus.Pending;
        ev.SentAt = null;
        ev.NextAttemptAt = null;
        ev.LastError = "replay";
        await _db.SaveChangesAsync(ct);
        return Ok(new { event_id = ev.OutboxEventId, status = "pending" });
    }

    private static string FormatUtc(DateTime dt)
    {
        if (dt.Kind != DateTimeKind.Utc) dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return dt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
    }
}

