using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Server.Sync;

namespace Restaurant.Server.Tests.Sockets;

/// <summary>
/// Fake Fleet Sync REST (POST /api/v1/outbox): запоминает тела запросов, статус ответа
/// конфигурируется тестом (200 accepted / 403 source_not_allowed / 400 invalid_body …).
/// </summary>
public sealed class FakeFleetSync : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly object _lock = new();
    private readonly List<JsonElement> _requests = new();

    public IReadOnlyList<JsonElement> Requests
    {
        get { lock (_lock) return _requests.ToList(); }
    }

    /// <summary>Статус ответа на следующий (и все последующие) запросы.</summary>
    public volatile int ResponseStatus = 200;

    public FakeFleetSync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapPost("/api/v1/outbox", async ctx =>
        {
            string? auth = ctx.Request.Headers.Authorization;
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
            lock (_lock) _requests.Add(doc.RootElement.Clone());
            ctx.Response.StatusCode = ResponseStatus;
            if (ResponseStatus == 200)
            {
                var results = doc.RootElement.GetProperty("events").EnumerateArray()
                    .Select(e => new { event_id = e.GetProperty("event_id").GetString(), status = "accepted" });
                await ctx.Response.WriteAsJsonAsync(new { results });
            }
            else
            {
                await ctx.Response.WriteAsJsonAsync(new { error_code = "source_not_allowed", message = "stub" });
            }
        });
    }

    public async Task<string> StartAsync()
    {
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return address;    // http://127.0.0.1:PORT
    }

    public async ValueTask DisposeAsync()
    {
        try { await _app.StopAsync(TimeSpan.FromSeconds(3)); }
        catch { /* ignore */ }
        await _app.DisposeAsync();
    }
}

/// <summary>SUT для OutboxSender: SQLite-БД + точка с FleetSyncBaseUrl на FakeFleetSync.</summary>
public sealed class OutboxHttpSut : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public SyncState State { get; } = new();
    public Guid PointId { get; } = Guid.CreateVersion7();

    private sealed class FixedHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;
        public FixedHttpClientFactory(HttpClient client) => _client = client;
        public HttpClient CreateClient(string name) => _client;
    }

    public OutboxHttpSut(FakeFleetSync fleet, string baseUrl)
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection, s => s.MaxBatchSize(1))
            .Options;

        using (var seed = new AppDbContext(options))
        {
            seed.Database.EnsureCreated();
            seed.Points.Add(new Point
            {
                PointId = PointId,
                Code = "OUT-001",
                Name = "Outbox Point",
                LegalEntity = "Test LLC",
                Timezone = "Europe/Moscow",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                GatewayWsUrl = "ws://127.0.0.1:1/ws",     // не используется (отправитель не стартует)
                FleetSyncBaseUrl = baseUrl,
                PointToken = "outbox-token"
            });
            seed.SaveChanges();
        }

        var services = new ServiceCollection();
        services.AddLogging(l => l.AddFilter(l => l >= LogLevel.Warning));
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection, s => s.MaxBatchSize(1)));
        services.AddSingleton(State);
        services.AddSingleton<GatewayConnection>();      // не стартует: SendFrameAsync безопасно no-op
        services.AddSingleton(Options.Create(new SyncOptions { SyncIntervalSec = 1, BatchSize = 100 }));
        services.AddSingleton<IHttpClientFactory>(new FixedHttpClientFactory(new HttpClient()));
        services.AddSingleton<OutboxSender>();
        _sp = services.BuildServiceProvider();
    }

    public Task StartAsync()
        => ((IHostedService)_sp.GetRequiredService<OutboxSender>()).StartAsync(default);

    public AppDbContext NewDbContext()
        => new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection, s => s.MaxBatchSize(1)).Options);

    /// <summary>Засеять outbox-событие напрямую в БД (в т.ч. с битым DataJson).</summary>
    public Guid SeedOutboxEvent(string type, string dataJson, DateTime? occurredAt = null)
    {
        var id = Guid.NewGuid();
        using var db = NewDbContext();
        db.OutboxEvents.Add(new OutboxEvent
        {
            OutboxEventId = id,
            Type = type,
            DataJson = dataJson,
            OccurredAt = occurredAt ?? DateTime.UtcNow,
            Status = OutboxStatus.Pending,
            Attempts = 0,
        });
        db.SaveChanges();
        return id;
    }

    public async ValueTask DisposeAsync()
    {
        await ((IHostedService)_sp.GetRequiredService<OutboxSender>()).StopAsync(default);
        await _sp.DisposeAsync();
        _connection.Dispose();
    }
}

public sealed class OutboxHttpTests
{
    private static async Task<JsonElement> WaitRequestAsync(FakeFleetSync fleet, int count, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (fleet.Requests.Count >= count) return fleet.Requests[count - 1];
            await Task.Delay(50);
        }
        throw new TimeoutException($"Fleet Sync получил {fleet.Requests.Count} запросов, ждали {count}");
    }

    /// <summary>Дождаться состояния события: запрос доходит до fake-сервера раньше, чем
    /// отправитель фиксирует результат в БД — прямая проверка после WaitRequestAsync гонится.</summary>
    private static async Task<OutboxEvent> WaitEventAsync(OutboxHttpSut sut, Guid id,
        Func<OutboxEvent, bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            using (var db = sut.NewDbContext())
            {
                var e = await db.OutboxEvents.AsNoTracking().SingleAsync(x => x.OutboxEventId == id);
                if (predicate(e)) return e;
            }
            await Task.Delay(50);
        }
        throw new TimeoutException($"Событие {id} не достигло ожидаемого состояния за {timeout.TotalSeconds:0.#}с");
    }

    private static Task<OutboxEvent> WaitStatusAsync(OutboxHttpSut sut, Guid id, OutboxStatus status)
        => WaitEventAsync(sut, id, e => e.Status == status, TimeSpan.FromSeconds(15));

    [Fact]
    public async Task Send_ValidEvent_MarkedSent_RequestBodyMatchesContract()
    {
        await using var fleet = new FakeFleetSync();
        var baseUrl = await fleet.StartAsync();
        await using var sut = new OutboxHttpSut(fleet, baseUrl);
        var id = sut.SeedOutboxEvent("reservation.status_changed",
            """{"reservation_id":"11111111-1111-4111-8111-111111111111","new_status":"confirmed"}""");
        await sut.StartAsync();

        var request = await WaitRequestAsync(fleet, 1, TimeSpan.FromSeconds(15));

        // Тело контракта: point_id + events[{event_id, type, occurred_at, data-dict}]
        Assert.Equal(sut.PointId.ToString(), request.GetProperty("point_id").GetString());
        var e = request.GetProperty("events").EnumerateArray().Single();
        Assert.Equal(id.ToString(), e.GetProperty("event_id").GetString());
        Assert.Equal("reservation.status_changed", e.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Object, e.GetProperty("data").ValueKind);
        Assert.Equal("confirmed", e.GetProperty("data").GetProperty("new_status").GetString());

        var stored = await WaitStatusAsync(sut, id, OutboxStatus.Sent);
        Assert.NotNull(stored.SentAt);
    }

    [Fact]
    public async Task Send_EmptyDataJson_GoesAsEmptyObject()
    {
        await using var fleet = new FakeFleetSync();
        var baseUrl = await fleet.StartAsync();
        await using var sut = new OutboxHttpSut(fleet, baseUrl);
        var id = sut.SeedOutboxEvent("table.status_changed", "");    // раньше: JsonException в цикле
        await sut.StartAsync();

        var request = await WaitRequestAsync(fleet, 1, TimeSpan.FromSeconds(15));
        var e = request.GetProperty("events").EnumerateArray().Single();
        Assert.Equal(JsonValueKind.Object, e.GetProperty("data").ValueKind);
        Assert.Equal(0, e.GetProperty("data").EnumerateObject().Count());   // {}

        var stored = await WaitStatusAsync(sut, id, OutboxStatus.Sent);
    }

    [Fact]
    public async Task Send_NonObjectDataJson_FailsLocally_BatchContinues()
    {
        await using var fleet = new FakeFleetSync();
        var baseUrl = await fleet.StartAsync();
        await using var sut = new OutboxHttpSut(fleet, baseUrl);
        // Раньше один такой элемент убивал весь пакет: 400 invalid_body → всё Failed.
        var badId = sut.SeedOutboxEvent("test.sync", "[1,2,3]");
        var goodId = sut.SeedOutboxEvent("order.status_changed", """{"order_id":"x","new_status":"ready"}""");
        await sut.StartAsync();

        var request = await WaitRequestAsync(fleet, 1, TimeSpan.FromSeconds(15));
        var events = request.GetProperty("events").EnumerateArray().ToList();
        Assert.Single(events);                       // битое событие не поехало
        Assert.Equal(goodId.ToString(), events[0].GetProperty("event_id").GetString());

        var bad = await WaitStatusAsync(sut, badId, OutboxStatus.Failed);
        Assert.Equal("invalid_data_json", bad.LastError);
        var good = await WaitStatusAsync(sut, goodId, OutboxStatus.Sent);
    }

    [Fact]
    public async Task Send_403Forbidden_RetriesInsteadOfPermanentFail()
    {
        await using var fleet = new FakeFleetSync { ResponseStatus = 403 };   // source_not_allowed: не из VPN-подсети
        var baseUrl = await fleet.StartAsync();
        await using var sut = new OutboxHttpSut(fleet, baseUrl);
        var id = sut.SeedOutboxEvent("reservation.status_changed", """{"reservation_id":"r","new_status":"seated"}""");
        await sut.StartAsync();

        await WaitRequestAsync(fleet, 1, TimeSpan.FromSeconds(15));
        // Раньше 403 = Failed НАВСЕГДА. Теперь событие ждёт ретрая (ScheduleRetry отмечает
        // Attempts/NextAttemptAt после ответа — ждём именно это).
        var stored = await WaitEventAsync(sut, id,
            e => e.Attempts >= 1 && e.Status == OutboxStatus.Pending, TimeSpan.FromSeconds(15));
        Assert.NotNull(stored.NextAttemptAt);

        // Конфигурацию починили (VPN подняли) — событие уходит на следующем цикле.
        // NextAttemptAt пододвигаем руками (backoff после 403 — 15с; тесту ждать незачем).
        fleet.ResponseStatus = 200;
        using (var db = sut.NewDbContext())
        {
            var ev = db.OutboxEvents.Single(e => e.OutboxEventId == id);
            ev.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            db.SaveChanges();
        }
        await WaitRequestAsync(fleet, 2, TimeSpan.FromSeconds(15));
        await WaitStatusAsync(sut, id, OutboxStatus.Sent);
    }

    [Fact]
    public async Task Send_400BadRequest_StillPermanentFail()
    {
        await using var fleet = new FakeFleetSync { ResponseStatus = 400 };
        var baseUrl = await fleet.StartAsync();
        await using var sut = new OutboxHttpSut(fleet, baseUrl);
        var id = sut.SeedOutboxEvent("test.sync", """{"a":1}""");
        await sut.StartAsync();

        await WaitRequestAsync(fleet, 1, TimeSpan.FromSeconds(15));
        await WaitStatusAsync(sut, id, OutboxStatus.Failed);   // тело не пройдёт валидацию никогда
    }
}
