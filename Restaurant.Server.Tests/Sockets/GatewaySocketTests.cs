
using Restaurant.Gateway.V1;
using Restaurant.Server.Sync;

namespace Restaurant.Server.Tests.Sockets;

public sealed class GatewaySocketTests
{
    /// <summary>Хелпер: поднять «шлюз» + точку и дождаться handshake.</summary>
    private static async Task<(FakeGateway Gateway, SyncSocketSut Sut)> StartAsync(
        Action<FakeGateway>? configureGateway = null,
        Action<SyncOptions>? configureSync = null)
    {
        var gateway = new FakeGateway();
        configureGateway?.Invoke(gateway);
        await gateway.StartAsync();
        var sut = new SyncSocketSut(gateway, configureSync);
        await sut.StartAsync();
        return (gateway, sut);
    }

    [Fact]
    public async Task Handshake_SendsHello_WithPointIdTokenAndProtocolVersion2_AndConnectsState()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));

        Assert.True(sut.State.IsConnected);
        Assert.NotNull(sut.State.LastHelloOk);

        var hello = Assert.IsType<Hello>(gateway.LastHello);
        Assert.Equal(sut.PointId.ToString(), hello.PointId);
        Assert.Equal(SyncSocketSut.Token, hello.Token);
        Assert.Equal(2u, hello.ProtocolVersion);
        // HelloOk от шлюза зафиксирован в состоянии точки (server_time/heartbeat приняты).
        var skew = Math.Abs((DateTimeOffset.UtcNow - sut.State.LastHelloOk!.Value).TotalSeconds);
        Assert.True(skew < 60, $"LastHelloOk слишком старый: {skew:0.##}с");
    }

    [Fact]
    public async Task Handshake_AuthFailedError_MarksStateDisconnectedWithAuthReason()
    {
        var (gateway, sut) = await StartAsync(g => g.HelloOverride = new Frame
        {
            Error = new Error { Code = ErrorCode.AuthFailed, Message = "token revoked" }
        });
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && sut.State.LastDisconnectReason is null)
            await Task.Delay(50);

        Assert.False(sut.State.IsConnected);
        Assert.StartsWith("auth_error:", sut.State.LastDisconnectReason);
        Assert.Contains("AuthFailed", sut.State.LastDisconnectReason);
    }

    [Fact]
    public async Task Ping_FromGateway_IsAnsweredWithPong_AndTouchesState()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));

        await gateway.SendFrameAsync(new Frame { Ping = new Ping() });

        await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.Pong,
            TimeSpan.FromSeconds(10));

        Assert.NotNull(sut.State.LastPing);
        Assert.True(gateway.Received.Any(f => f.BodyCase == Frame.BodyOneofCase.Pong),
            "Pong должен быть в логе полученных кадров");
    }

    [Fact]
    public async Task HeartbeatTimeout_WhenGatewaySilent_DisconnectsAndReconnects()
    {
        // heartbeat_sec=1 => точка берёт max(5,1)=5с, multiplier=1 => тишина 5с = разрыв.
        var (gateway, sut) = await StartAsync(g => g.HeartbeatSec = 1);
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (DateTime.UtcNow < deadline && sut.State.LastDisconnectReason != "heartbeat_timeout")
            await Task.Delay(100);

        Assert.Equal("heartbeat_timeout", sut.State.LastDisconnectReason);

        // После разрыва точка реконнектится (ReconnectMinSec=1) и снова здоровается.
        deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && gateway.HelloCount < 2)
            await Task.Delay(100);
        Assert.True(gateway.HelloCount >= 2, $"Ожидался повторный Hello, получено {gateway.HelloCount}");
    }

    [Fact]
    public async Task UpdateAvailable_CountedOncePerNoticeId()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));

        // Раньше кадр падал в debug-лог («Unknown/ignored»). Теперь: уникальные notice_id
        // считаются (SyncState.UpdateAvailable), дубли от шлюза на реконнектах — нет.
        await gateway.SendFrameAsync(new Frame
        {
            UpdateAvailable = new UpdateAvailable { Kind = "software", Version = 5, NoticeId = "n-1" }
        });
        await gateway.SendFrameAsync(new Frame
        {
            UpdateAvailable = new UpdateAvailable { Kind = "software", Version = 5, NoticeId = "n-1" }
        });
        await gateway.SendFrameAsync(new Frame
        {
            UpdateAvailable = new UpdateAvailable { Kind = "config", NoticeId = "n-2" }
        });

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && sut.State.UpdateAvailable < 2)
            await Task.Delay(50);

        Assert.Equal(2, sut.State.UpdateAvailable);
    }

    [Fact]
    public async Task BusinessResponse_FromGateway_CountedAndErrorsTracked()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));

        // Ответы шлюза на наши запросы (например, сохранение MenuSnapshot в menu-service).
        // Раньше — «Unknown/ignored frame body»; ошибки сохранения терялись молча.
        await gateway.SendFrameAsync(new Frame
        {
            BusinessResponse = new BusinessResponse
            {
                RequestId = "r1", Operation = "menu_snapshot", Success = true
            }
        });
        await gateway.SendFrameAsync(new Frame
        {
            BusinessResponse = new BusinessResponse
            {
                RequestId = "r2", Operation = "menu_snapshot", Success = false,
                ErrorCode = "invalid_menu", Message = "payload.items must be a non-empty list"
            }
        });

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && sut.State.BusinessResponses < 2)
            await Task.Delay(50);

        Assert.Equal(2, sut.State.BusinessResponses);
        Assert.Equal(1, sut.State.BusinessResponseErrors);
    }

    [Fact]
    public async Task GatewayClosesConnection_PointReconnectsAndRehandshakes()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));

        await gateway.CloseClientAsync();

        // Точка видит Close, отчитывается причиной и через ReconnectMinSec=1 коннектится заново.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline
            && (gateway.HelloCount < 2 || !sut.State.IsConnected))
            await Task.Delay(100);

        Assert.True(gateway.HelloCount >= 2, $"Ожидался реконнект, Hello получено {gateway.HelloCount}");
        Assert.True(sut.State.IsConnected);
        Assert.StartsWith("closed_by_gateway:", sut.State.LastDisconnectReason);
    }
}
