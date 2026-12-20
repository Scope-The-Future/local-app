using Microsoft.Extensions.Options;
using Restaurant.Infrastructure.Persistence;
using System.Net.WebSockets;
using Microsoft.EntityFrameworkCore;
using Restaurant.Domain;
using Restaurant.Gateway.V1;
using Google.Protobuf;

namespace Restaurant.Server.Sync;

public sealed class GatewayConnection : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly SyncOptions _opt;
    private readonly SyncState _state;
    private readonly ILogger<GatewayConnection> _log;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    // Диспетчер НЕ в конструкторе — иначе цикл GatewayConnection -> SyncRequestDispatcher
    // -> GatewayConnection. Разрешаем лениво из скопа на каждый кадр (singleton, дёшево).
    private ClientWebSocket? _ws;

    public GatewayConnection(
        IServiceScopeFactory scopes,
        IOptions<SyncOptions> opt,
        SyncState state,
        ILogger<GatewayConnection> log)
    {
        _scopes = scopes;
        _opt = opt.Value;
        _state = state;
        _log = log;
    }

    /// <summary>Отправить кадр наружу</summary>
    public async Task SendFrameAsync(Frame frame, CancellationToken ct)
    {
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open) return;

        await _sendLock.WaitAsync(ct);
        try { await ws.SendAsync(frame.ToByteArray(), WebSocketMessageType.Binary, endOfMessage: true, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogDebug(ex, "SendFrame failed (will recover via reconnect)");
        }
        finally { _sendLock.Release(); }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _log.LogInformation("GatewayConnection started");
        var delay = TimeSpan.FromSeconds(_opt.ReconnectMinSec);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(ct);
                delay = TimeSpan.FromSeconds(_opt.ReconnectMinSec); // сброс после успешной сессии
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (WebSocketException ex)
            {
                _log.LogWarning(ex, "WS disconnected: {Status}", ex.WebSocketErrorCode);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "GatewayConnection loop error");
            }

            try { await Task.Delay(delay, ct); }
            catch (OperationCanceledException) { break; }

            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, _opt.ReconnectMaxSec));
        }

        _log.LogInformation("GatewayConnection stopped");
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        var cfg = await LoadPointAsync(ct);
        if (cfg is null || !cfg.IsActive)
        {
            _state.SetDisconnected("point_not_configured");
            _log.LogWarning("Point row missing or inactive; retry in {s}s", _opt.ReconnectMinSec);
            await Task.Delay(TimeSpan.FromSeconds(_opt.ReconnectMinSec), ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(cfg.GatewayWsUrl) || string.IsNullOrWhiteSpace(cfg.PointToken))
        {
            _state.SetDisconnected("ws_url_or_token_missing");
            _log.LogWarning("GatewayWsUrl or PointToken is empty in Points table; waiting for config");
            await Task.Delay(TimeSpan.FromSeconds(_opt.ReconnectMinSec), ct);
            return;
        }

        using var ws = new ClientWebSocket();
        _ws = ws;

        await ws.ConnectAsync(new Uri(cfg.GatewayWsUrl!), ct);
        _log.LogInformation("WS connected to {Url}", cfg.GatewayWsUrl);

        // 1. Handshake: hello в течение 10 сек, ждём hello_ok. protocol_version = 2.
        await SendFrameInternalAsync(new Frame
        {
            Hello = new Hello
            {
                PointId = cfg.PointId.ToString(),
                Token = cfg.PointToken!,
                ProtocolVersion = 2
            }
        }, ct);

        using var hs = CancellationTokenSource.CreateLinkedTokenSource(ct);
        hs.CancelAfter(TimeSpan.FromSeconds(_opt.HandshakeTimeoutSec));

        Frame? first;
        try { first = await ReceiveFrameAsync(ws, hs.Token); }
        catch (OperationCanceledException) when (hs.IsCancellationRequested)
        {
            _state.SetDisconnected("handshake_timeout");
            _log.LogError("Handshake timeout: no hello_ok in {s}s", _opt.HandshakeTimeoutSec);
            return;
        }

        if (first is null || first.BodyCase != Frame.BodyOneofCase.HelloOk)
        {
            var code = first?.BodyCase.ToString() ?? "null";
            if (first?.BodyCase == Frame.BodyOneofCase.Error)
            {
                _state.SetDisconnected($"auth_error:{first.Error.Code}");
                _log.LogError("Handshake error from gateway: {Code} {Msg}", first.Error.Code, first.Error.Message);
                if (first.Error.Code == ErrorCode.AuthFailed)
                {
                    _log.LogError("AUTH_FAILED — token likely revoked. Stopping reconnect until PointToken is updated in DB.");
                    await Task.Delay(TimeSpan.FromMinutes(1), ct);
                }
            }
            else
            {
                _state.SetDisconnected($"bad_hello_response:{code}");
                _log.LogError("Handshake failed: expected hello_ok, got {Body}", code);
            }
            return;
        }

        var heartbeat = TimeSpan.FromSeconds(Math.Max(5, first.HelloOk.HeartbeatSec));
        var serverTime = DateTimeOffset.FromUnixTimeMilliseconds(first.HelloOk.ServerTimeUnixMs);
        _state.SetConnected();
        _log.LogInformation("Handshake OK: server_time={ServerTime}, heartbeat={Hb}s",
            serverTime, heartbeat.TotalSeconds);

        // 2. Рабочий цикл. Шлюз шлёт ping — отвечаем pong; бизнес-кадры — в диспетчер.
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            using var silence = CancellationTokenSource.CreateLinkedTokenSource(ct);
            silence.CancelAfter(TimeSpan.FromTicks(heartbeat.Ticks * _opt.HeartbeatTimeoutMultiplier));

            Frame? frame;
            try { frame = await ReceiveFrameAsync(ws, silence.Token); }
            catch (OperationCanceledException) when (silence.IsCancellationRequested)
            {
                _state.SetDisconnected("heartbeat_timeout");
                _log.LogWarning("Heartbeat timeout: no frames in {s}s, closing",
                    heartbeat.TotalSeconds * _opt.HeartbeatTimeoutMultiplier);
                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "heartbeat timeout", ct); }
                catch { /* ignore */ }
                return;
            }
            catch (WebSocketException ex)
            {
                _state.SetDisconnected($"ws_error:{ex.WebSocketErrorCode}");
                throw;
            }

            if (frame is null)
            {
                _state.SetDisconnected($"closed_by_gateway:{ws.CloseStatus}");
                _log.LogInformation("Closed by gateway: {Status} {Descr}", ws.CloseStatus, ws.CloseStatusDescription);
                return;
            }

            _state.TouchFrameReceived();
            await HandleFrameAsync(frame, ct);
        }
    }

    private async Task HandleFrameAsync(Frame frame, CancellationToken ct)
    {
        switch (frame.BodyCase)
        {
            // Контрольные кадры
            case Frame.BodyOneofCase.Ping:
                _state.TouchPing();
                await SendFrameInternalAsync(new Frame { Pong = new Pong() }, ct);
                break;
            case Frame.BodyOneofCase.Pong:
                _state.TouchPing();
                break;
            case Frame.BodyOneofCase.UpdateAvailable:
                _log.LogDebug("UpdateAvailable from gateway: kind={Kind} notice_id={Id}",
                    frame.UpdateAvailable.Kind, frame.UpdateAvailable.NoticeId);
                break;
            case Frame.BodyOneofCase.Error:
                _log.LogWarning("Gateway error: {Code} {Msg}", frame.Error.Code, frame.Error.Message);
                if (frame.Error.Code == ErrorCode.AuthFailed)
                {
                    _state.SetDisconnected("auth_failed_runtime");
                    _log.LogError("Auth failed in runtime — token likely revoked.");
                }
                break;

            // Бизнес-запросы и события от шлюза — в диспетчер (LocalApi → BusinessResponse)
            case Frame.BodyOneofCase.MenuRequest:
            case Frame.BodyOneofCase.GetOrderStatus:
            case Frame.BodyOneofCase.GetReservationStatus:
            case Frame.BodyOneofCase.PlaceOnlineOrder:
            case Frame.BodyOneofCase.PlaceReservation:
            case Frame.BodyOneofCase.CancelReservation:
            case Frame.BodyOneofCase.GetTablesAvailability:
            case Frame.BodyOneofCase.OrderEvent:
            case Frame.BodyOneofCase.MasterdataBatch:
                try
                {
                    using var scope = _scopes.CreateScope();
                    var dispatcher = scope.ServiceProvider.GetRequiredService<SyncRequestDispatcher>();
                    await dispatcher.HandleAsync(frame, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _log.LogError(ex, "Dispatcher error for frame {Body}", frame.BodyCase);
                }
                break;

            case Frame.BodyOneofCase.None:
            default:
                _log.LogWarning("Unknown/ignored frame body: {Body}", frame.BodyCase);
                break;
        }
    }

    private async Task SendFrameInternalAsync(Frame frame, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct);
        try
        {
            if (_ws is null) return;
            await _ws.SendAsync(frame.ToByteArray(), WebSocketMessageType.Binary, endOfMessage: true, ct);
        }
        finally { _sendLock.Release(); }
    }

    private static async Task<Frame?> ReceiveFrameAsync(ClientWebSocket ws, CancellationToken ct)
    {
        // Кадр не больше 64 КБ по контракту. +1 чтобы заметить превышение.
        var buffer = new byte[64 * 1024 + 1];
        var count = 0;
        while (true)
        {
            var res = await ws.ReceiveAsync(buffer.AsMemory(count), ct);
            if (res.MessageType == WebSocketMessageType.Close) return null;
            count += res.Count;
            if (res.EndOfMessage) break;
            if (count >= buffer.Length)
                throw new InvalidDataException("Frame exceeds 64 KB");
        }
        return Frame.Parser.ParseFrom(buffer, 0, count);
    }

    private async Task<Point?> LoadPointAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Points.AsNoTracking().FirstOrDefaultAsync(ct);
    }

    public override void Dispose()
    {
        _sendLock.Dispose();
        base.Dispose();
    }
}