using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Server.Controllers;
using Restaurant.Server.Hubs;
using Restaurant.Server.Services;
using Restaurant.Server.Sync;

namespace Restaurant.Server.Tests.Sockets;

public sealed class SyncSocketSut : IAsyncDisposable
{
    public const string Token = "test-token-123";

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    private readonly ServiceProvider _sp;

    public FakeGateway Gateway { get; }
    public SyncState State { get; } = new();
    public DishImageUploadSender UploadSender => _sp.GetRequiredService<DishImageUploadSender>();
    public Guid PointId { get; } = Guid.CreateVersion7();
    public FakeOrderHubClient HubClient { get; } = new();
    public FakeBookingHubClient BookingClient { get; } = new();
    public RecordingNotifier InnerNotifier { get; }
    public IServiceScopeFactory Scopes => _sp.GetRequiredService<IServiceScopeFactory>();
    private int _numberSeq;

    public SyncSocketSut(FakeGateway gateway, Action<SyncOptions>? configure = null)
    {
        Gateway = gateway;

        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection, sqlite => sqlite.MaxBatchSize(1)) // как в SqliteTestDb: без батчей
            .Options;

        using (var seed = new AppDbContext(_options))
        {
            seed.Database.EnsureCreated();
            SeedReference(seed);
            seed.Points.Add(new Point
            {
                PointId = PointId,
                Code = "TEST-001",
                Name = "Test Point",
                LegalEntity = "Test LLC",
                Timezone = "Europe/Moscow",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                GatewayWsUrl = gateway.Url,   // коннектимся к тестовому «шлюзу»
                PointToken = Token
            });
            seed.SaveChanges();
        }

        InnerNotifier = new RecordingNotifier(HubClient);

        var services = new ServiceCollection();
        services.AddLogging(l => l.AddFilter(l => l >= LogLevel.Warning));

        // Как в Program.cs: одна shared-коннекция на всё время теста.
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection, s => s.MaxBatchSize(1)));

        // Контроллеры как сервисы — LocalApi зовёт их напрямую из скопа.
        services.AddTransient<OrderController>();
        services.AddTransient<MenuController>();
        services.AddTransient<BookingController>();
        services.AddSingleton<IDishImageStore, FakeDishImageStore>();

        // Декораторы поверх шпионов: OrderController зовёт Notify -> декоратор пишет outbox и
        // пушит OrderStatusChanged в GatewayConnection -> FakeGateway получает кадр.
        services.AddSingleton<IOrderHubNotifier>(sp => new OrderHubNotifierWithSync(
            InnerNotifier,
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<GatewayConnection>(),
            State,
            sp.GetRequiredService<ILogger<OrderHubNotifierWithSync>>()));
        services.AddSingleton<IBookingHubNotifier>(sp => new BookingHubNotifierWithSync(
            new RecordingBookingNotifier(BookingClient),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<GatewayConnection>(),
            sp.GetRequiredService<ILogger<BookingHubNotifierWithSync>>()));

        services.AddSingleton(State);
        services.AddSingleton<LocalApi>();
        services.AddSingleton<SyncRequestDispatcher>();
        services.AddSingleton<GatewayConnection>();

        // Отправитель фото блюд: регистрируем (GatewayConnection прокидывает ему Result-кадры),
        // но НЕ стартуем как hosted — тесты гоняют UploadAsync вручную.
        services.AddSingleton<DishImageUploadSender>();

        var opt = new SyncOptions
        {
            ReconnectMinSec = 1,          // быстрые реконнекты для тестов таймаутов/разрывов
            ReconnectMaxSec = 2,
            HandshakeTimeoutSec = 5,
            HeartbeatTimeoutMultiplier = 1
        };
        configure?.Invoke(opt);
        services.AddSingleton(Options.Create(opt));

        _sp = services.BuildServiceProvider();
    }

    /// <summary>Запустить GatewayConnection (IHostedService.StartAsync → ExecuteAsync в фоне).</summary>
    public async Task StartAsync()
        => await ((IHostedService)_sp.GetRequiredService<GatewayConnection>()).StartAsync(default);

    /// <summary>Дождаться завершённого handshake (hello_ok получен, SyncState.IsConnected).</summary>
    public async Task WaitConnectedAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (State.IsConnected && State.LastHelloOk is not null) return;
            await Task.Delay(25);
        }
        throw new TimeoutException($"Точка не подключилась за {timeout.TotalSeconds:0.##}с. " +
            $"LastDisconnectReason={State.LastDisconnectReason}");
    }

    /// <summary>Новый одноразовый контекст над той же коннекцией (посев/чтение из тестов).</summary>
    public AppDbContext NewDbContext() => new(_options);

    /// <summary>Строки outbox (проверка durable-дублирования WS-событий).</summary>
    public IReadOnlyList<Domain.OutboxEvent> OutboxRows()
    {
        using var db = NewDbContext();
        return db.OutboxEvents.AsNoTracking().OrderBy(e => e.OccurredAt).ToList();
    }

    /// <summary>Посев заказа с одной позицией (как Sut.SeedOrderWithItem, throwaway-контекст).</summary>
    public (Order Order, OrderItem Item) SeedOrderWithItem(
        Guid dishId, short stationId, decimal unitPrice, int qty,
        OrderStatus orderStatus = OrderStatus.Accepted,
        OrderItemStatus itemStatus = OrderItemStatus.Accepted)
    {
        var now = DateTime.UtcNow;
        var order = new Order
        {
            OrderId = Guid.CreateVersion7(),
            Number = ++_numberSeq,
            Source = OrderSource.Hall,
            Status = orderStatus,
            OperationId = Guid.CreateVersion7(),
            CreatedAt = now,
            Items = new()
            {
                new OrderItem
                {
                    OrderItemId = Guid.CreateVersion7(),
                    MenuItemId = dishId,
                    StationId = stationId,
                    DishName = null,
                    UnitPrice = unitPrice,
                    Qty = qty,
                    Status = itemStatus,
                    CreatedAt = now,
                    UpdatedAt = now,
                }
            }
        };
        order.TotalAmount = order.Items.Where(i => i.Status != OrderItemStatus.Cancelled).Sum(i => i.UnitPrice * i.Qty);
        using (var seed = NewDbContext())
        {
            seed.Orders.Add(order);
            seed.SaveChanges();
        }
        return (order, order.Items[0]);
    }

    /// <summary>Посев брони на стол 5 (для GetReservationStatus/CancelReservation).</summary>
    public Guid SeedReservation(DateTime startsAtUtc, int durationMinutes = 90,
        ReservationStatus status = ReservationStatus.Confirmed)
    {
        var id = Guid.CreateVersion7();
        var now = DateTime.UtcNow;
        using (var seed = NewDbContext())
        {
            seed.TableReservations.Add(new TableReservation
            {
                TableReservationId = id,
                RestaurantTableId = TestIds.Table5,
                StartsAt = startsAtUtc,
                EndsAt = startsAtUtc.AddMinutes(durationMinutes),
                DurationMinutes = durationMinutes,
                Status = status,
                GuestName = "Иванов",
                GuestCount = 2,
                OperationId = Guid.CreateVersion7(),
                CreatedAt = now,
                UpdatedAt = now
            });
            seed.SaveChanges();
        }
        return id;
    }

    /// <summary>Посев активного меню (для MenuRequest). Возвращает Version засеянного меню.</summary>
    public int SeedMenu(int version = 7)
    {
        using (var seed = NewDbContext())
        {
            seed.Menus.Add(new Menu
            {
                MenuId = Guid.CreateVersion7(),
                Name = "Основное меню",
                Version = version,
                Status = PublicationStatus.Approved,
                EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow)
            });
            seed.SaveChanges();
        }
        return version;
    }

    private static void SeedReference(AppDbContext db)
    {
        // Зеркало SqliteTestDb.SeedReference: станции засеяны HasData, остальное здесь.
        db.Dishes.AddRange(
            new Dish { DishId = TestIds.Borsch, Code = "borsch", Name = "Борщ", Category = "soups", Station = Station.Kitchen, BasePrice = 350m, Status = PublicationStatus.Approved },
            new Dish { DishId = TestIds.Coffee, Code = "espresso", Name = "Эспрессо", Category = "drinks", Station = Station.Bar, BasePrice = 150m, Status = PublicationStatus.Approved },
            new Dish
            {
                DishId = TestIds.Unavailable,
                Code = "ravioli",
                Name = "Равиоли",
                Category = "mains",
                Station = Station.Kitchen,
                BasePrice = 420m,
                Status = PublicationStatus.Approved,
                MenuOverride = new MenuOverride { DishId = TestIds.Unavailable, IsAvailable = false }
            },
            new Dish { DishId = TestIds.Stopped, Code = "tea", Name = "Чай", Category = "drinks", Station = Station.Bar, BasePrice = 90m, Status = PublicationStatus.Approved });
        db.RestaurantTables.Add(new RestaurantTable { RestaurantTableId = TestIds.Table5, Number = "5", Capacity = 4 });
        db.StopList.Add(new StopList { MenuItemId = TestIds.Stopped, Reason = "out of stock", CreatedAt = DateTime.UtcNow, CreatedBy = Guid.NewGuid() });
        db.SaveChanges();
    }

    public async ValueTask DisposeAsync()
    {
        await ((IHostedService)_sp.GetRequiredService<GatewayConnection>()).StopAsync(default);
        await _sp.DisposeAsync();
        _connection.Dispose();
    }
}
