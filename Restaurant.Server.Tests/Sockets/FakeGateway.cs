using Google.Protobuf;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Restaurant.Gateway.V1;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

namespace Restaurant.Server.Tests.Sockets;

public sealed class FakeGateway : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly object _logLock = new();
    private readonly List<Frame> _log = new();
    private readonly Channel<Frame> _incoming = Channel.CreateUnbounded<Frame>(new UnboundedChannelOptions
    {
        SingleReader = false,
        SingleWriter = true
    });

    private WebSocket? _ws;

    public string Url { get; private set; } = "";

    /// <summary>Последний Hello от точки (point_id/token/protocol_version).</summary>
    public Hello? LastHello { get; private set; }

    /// <summary>Сколько Hello получено (после разрыва точки реконнектится и шлёт заново).</summary>
    public int HelloCount { get; private set; }

    /// <summary>Сколько WS-соединений принято.</summary>
    public int Connections { get; private set; }

    /// <summary>heartbeat_sec, который шлюз объявляет в HelloOk (минимум 5 на стороне точки).</summary>
    public uint HeartbeatSec { get; set; } = 30;

    /// <summary>Если задан — шлюз отвечает на Hello этим кадром вместо HelloOk (негативные сценарии).</summary>
    public Frame? HelloOverride { get; set; }

    /// <summary>Все кадры, полученные от точки, в порядке прихода.</summary>
    public IReadOnlyList<Frame> Received
    {
        get { lock (_logLock) return _log.ToList(); }
    }

    public FakeGateway()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        _app = builder.Build();
        _app.UseWebSockets();
        _app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await ServeClientAsync(ws);
        });
    }

    public async Task StartAsync()
    {
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        // "http://127.0.0.1:54321" -> "ws://127.0.0.1:54321/ws"
        Url = address.Replace("http://", "ws://") + "/ws";
    }

    /// <summary>Отправить кадр точке от имени шлюза.</summary>
    public async Task SendFrameAsync(Frame frame)
    {
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open) return;
        await _sendLock.WaitAsync(_cts.Token);
        try { await ws.SendAsync(frame.ToByteArray(), WebSocketMessageType.Binary, true, _cts.Token); }
        finally { _sendLock.Release(); }
    }

    public async Task<Frame> WaitReceivedAsync(Func<Frame, bool> predicate, TimeSpan timeout, int matchIndex = 0)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            // Полный рескан лога на каждой итерации: кадры могут прийти пачкой
            // (снапшот + бизнес-ответ), и проверять только последний — значит потерять первый.
            lock (_logLock)
            {
                var matched = 0;
                foreach (var f in _log)
                    if (predicate(f))
                    {
                        if (matched == matchIndex) return f;
                        matched++;
                    }
            }

            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) break;
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                cts.CancelAfter(remaining);
                await _incoming.Reader.WaitToReadAsync(cts.Token);
                _incoming.Reader.TryRead(out _);   // потребить одно уведомление из канала
            }
            catch (OperationCanceledException) when (!_cts.IsCancellationRequested)
            {
                break; // таймаут ожидания
            }
        }
        throw new TimeoutException($"Кадр не получен за {timeout.TotalSeconds:0.##}с. " +
            $"Получено: {string.Join(", ", Received.Select(f => f.BodyCase))}");
    }

    /// <summary>Закрыть соединение с точки зрения шлюза (точка должна реконнектиться).
    /// Гонки с параллельным receive-циклом и с dispose'ом старого сокета глотаем: для теста
    /// важен сам факт закрытия, а не способ, которым WS-слой его отрапортует.</summary>
    public async Task CloseClientAsync()
    {
        var ws = _ws;
        if (ws is null) return;
        try
        {
            if (ws.State == WebSocketState.Open)
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "gateway closing", CancellationToken.None);
        }
        catch (Exception) when (ws.State is WebSocketState.Aborted or WebSocketState.Closed)
        { /* уже закрыт/оборван параллельным циклом */ }
        catch (ObjectDisposedException)
        { /* сокет уже disposed */ }
        catch (WebSocketException)
        { /* точка оборвала соединение */ }
    }

    private async Task ServeClientAsync(WebSocket ws)
    {
        _ws = ws;
        Connections++;
        try
        {
            while (ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
            {
                var frame = await ReceiveFrameAsync(ws, _cts.Token);
                if (frame is null) break; // Close от точки или разрыв

                lock (_logLock) _log.Add(frame);
                _incoming.Writer.TryWrite(frame);

                if (frame.BodyCase == Frame.BodyOneofCase.Hello)
                {
                    LastHello = frame.Hello;
                    HelloCount++;
                    var reply = HelloOverride ?? new Frame
                    {
                        HelloOk = new HelloOk
                        {
                            ServerTimeUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                            HeartbeatSec = HeartbeatSec
                        }
                    };
                    await SendFrameAsync(reply);
                }
            }
        }
        catch (OperationCanceledException) { /* остановка теста */ }
        catch (WebSocketException) { /* точка оборвала соединение */ }
        finally
        {
            if (ReferenceEquals(_ws, ws)) _ws = null;
        }
    }

    private static async Task<Frame?> ReceiveFrameAsync(WebSocket ws, CancellationToken ct)
    {
        // Зеркало буфера GatewayConnection: кадр не больше 64 КБ, +1 чтобы увидеть превышение.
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

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        var ws = _ws;
        if (ws is not null)
        {
            try { if (ws.State == WebSocketState.Open) await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "test dispose", CancellationToken.None); }
            catch { /* ignore */ }
            ws.Dispose();
        }
        try
        {
            using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _app.StopAsync(stopCts.Token);
        }
        catch { /* ignore */ }
        await _app.DisposeAsync();
        _cts.Dispose();
        _sendLock.Dispose();
    }
}
