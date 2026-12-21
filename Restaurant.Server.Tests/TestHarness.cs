using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Contracts.Bookings.Hubs;
using Restaurant.Contracts.Bookings.Hubs.Events;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Contracts.Orders.Hubs;
using Restaurant.Contracts.Orders.Hubs.Events;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Server.Controllers;
using Restaurant.Server.Hubs;

namespace Restaurant.Server.Tests;

/// <summary>Общие фиксированные ID справочника (блюда/стол), чтобы тесты читались без магических Guid.</summary>
public static class TestIds
{
    public static readonly Guid Borsch = Guid.Parse("11111111-1111-4111-8111-111111111111"); // kitchen, 350
    public static readonly Guid Coffee = Guid.Parse("22222222-2222-4222-8222-222222222222"); // bar,     150
    public static readonly Guid Unavailable = Guid.Parse("33333333-3333-4333-8333-333333333333"); // kitchen, MenuOverride.IsAvailable=false
    public static readonly Guid Stopped = Guid.Parse("44444444-4444-4444-8444-444444444444"); // bar,     в стоп-листе
    public static readonly Guid Table5 = Guid.Parse("55555555-5555-4555-8555-555555555555");
}

/// <summary>
/// Mock-БД: настоящая AppDbContext поверх SQLite in-memory (:memory:). Connection держим открытым
/// до Dispose; все контексты (сид + контроллер) разделяют эту connection (внешнею, не dispose'ится
/// контекстом). EnsureCreated строит схему из конфигураций (check-констрейнты, enum-конвертеры,
/// уникальные индексы) — это не Npgsql-миграции, а модель. Поддерживает транзакции (нужно для Create).
///
/// Два важных для стабильности момента:
/// 1) MaxBatchSize(1) — иначе EF Core SQLite батчит INSERT+UPDATE в один roundtrip и misread'ит
///    rows-affected для UPDATE, бросая DbUpdateConcurrencyException ("expected 1 affected 0") на
///    AddItem (INSERT нового OrderItem + UPDATE родительского Order в одном SaveChanges).
/// 2) Сид (reference + заказы) делаем в THROWSAWAY-контексте, а контроллер работает со СВЕЖИМ
///    контекстом — так в трекере нет сущностей из сида, и UPDATE идёт по данным, только что
///    прочитанным из БД (original values = DB values).
/// </summary>
public sealed class SqliteTestDb : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<AppDbContext> _options;
    public AppDbContext Db { get; }

    public SqliteTestDb()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection, sqlite => sqlite.MaxBatchSize(1))
            .Options;

        // Схему + справочник сеем в одноразовом контексте, потом его выбрасываем.
        using (var seed = new AppDbContext(_options))
        {
            seed.Database.EnsureCreated();
            SeedReference(seed);
        }

        // Контроллер работает со свежим контекстом над той же (живой) connection.
        Db = new AppDbContext(_options);
    }

    /// <summary>Новый одноразовый контекст над той же connection — для посевной записи заказов в тестах.</summary>
    public AppDbContext NewSeedContext() => new(_options);

    private static void SeedReference(AppDbContext db)
    {
        // PreparationStation Id=1 "kitchen", Id=2 "bar" уже засеяны через HasData в PreparationStationConfiguration.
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

    public void Dispose() { Db.Dispose(); _connection.Dispose(); }
}

/// <summary>
/// Моделированное клиентское приложение: реализует IOrderHubClient и записывает все полученные
/// события (как это делали бы .On-обработчики реального клиента хаба — дисплея/официанта).
/// </summary>
public sealed class FakeOrderHubClient : IOrderHubClient
{
    public List<OrderCreatedEvent> Created { get; } = new();
    public List<OrderCancelledEvent> Cancelled { get; } = new();
    public List<OrderItemStatusChangedEvent> ItemStatusChanged { get; } = new();
    public List<OrderStatusChangedEvent> StatusChanged { get; } = new();
    public List<OrderItemsAddedEvent> ItemsAdded { get; } = new();

    public int TotalNotifications =>
        Created.Count + Cancelled.Count + ItemStatusChanged.Count + StatusChanged.Count + ItemsAdded.Count;
    public bool AnyNotifications => TotalNotifications > 0;
    public void Clear()
    {
        Created.Clear(); Cancelled.Clear(); ItemStatusChanged.Clear();
        StatusChanged.Clear(); ItemsAdded.Clear();
    }

    public Task OrderItemStatusChanged(OrderItemStatusChangedEvent e) { ItemStatusChanged.Add(e); return Task.CompletedTask; }
    public Task OrderStatusChanged(OrderStatusChangedEvent e) { StatusChanged.Add(e); return Task.CompletedTask; }
    public Task OrderItemsAdded(OrderItemsAddedEvent e) { ItemsAdded.Add(e); return Task.CompletedTask; }
    public Task OrderCreated(OrderCreatedEvent e) { Created.Add(e); return Task.CompletedTask; }
    public Task OrderCancelled(OrderCancelledEvent e) { Cancelled.Add(e); return Task.CompletedTask; }
}

/// <summary>
/// IOrderHubNotifier-шпион: контроллер зовёт его Notify-методы, а он строит те же event-объекты,
/// что и реальный OrderHubNotifier, и диспатчит их в FakeOrderHubClient. Так в одном месте —
/// и «контроллер попросил пушнуть», и «клиент получил».
/// </summary>
public sealed class RecordingNotifier : IOrderHubNotifier
{
    public FakeOrderHubClient Client { get; }
    public RecordingNotifier(FakeOrderHubClient client) => Client = client;

    public Task NotifyItemStatusChangedAsync(Guid orderId, Guid itemId, OrderItemStatus oldStatus, OrderItemStatus newStatus, DateTime atUtc, CancellationToken ct = default)
    { Client.OrderItemStatusChanged(new OrderItemStatusChangedEvent(orderId, itemId, oldStatus, newStatus, atUtc)); return Task.CompletedTask; }

    public Task NotifyOrderStatusChangedAsync(Guid orderId, OrderStatus oldStatus, OrderStatus newStatus, DateTime atUtc, CancellationToken ct = default)
    { Client.OrderStatusChanged(new OrderStatusChangedEvent(orderId, oldStatus, newStatus, atUtc)); return Task.CompletedTask; }

    public Task NotifyOrderItemsAddedAsync(Guid orderId, IReadOnlyList<OrderItemDto> addedItems, decimal totalAmount, DateTime atUtc, CancellationToken ct = default)
    { Client.OrderItemsAdded(new OrderItemsAddedEvent(orderId, addedItems, totalAmount, atUtc)); return Task.CompletedTask; }

    public Task NotifyOrderCreatedAsync(Guid orderId, OrderDto order, DateTime atUtc, CancellationToken ct = default)
    { Client.OrderCreated(new OrderCreatedEvent(orderId, order, atUtc)); return Task.CompletedTask; }

    public Task NotifyOrderCancelledAsync(Guid orderId, OrderDto order, string? reason, DateTime atUtc, CancellationToken ct = default)
    { Client.OrderCancelled(new OrderCancelledEvent(orderId, order, reason, atUtc)); return Task.CompletedTask; }
}

/// <summary>
/// Моделированное клиентское приложение хаба столов: реализует IBookingHubClient и записывает все
/// полученные события (как это делали бы .On-обработчики реального клиента хаба — хоста/дисплея).
/// </summary>
public sealed class FakeBookingHubClient : IBookingHubClient
{
    public List<TableStatusChangedEvent> StatusChanged { get; } = new();
    public List<TableCreatedEvent> Created { get; } = new();
    public List<TableDeletedEvent> Deleted { get; } = new();
    public List<TableCapacityChangedEvent> CapacityChanged { get; } = new();

    public int TotalNotifications =>
        StatusChanged.Count + Created.Count + Deleted.Count + CapacityChanged.Count;
    public bool AnyNotifications => TotalNotifications > 0;
    public void Clear()
    {
        StatusChanged.Clear(); Created.Clear(); Deleted.Clear(); CapacityChanged.Clear();
    }

    public Task TableStatusChanged(TableStatusChangedEvent e) { StatusChanged.Add(e); return Task.CompletedTask; }
    public Task TableCreated(TableCreatedEvent e) { Created.Add(e); return Task.CompletedTask; }
    public Task TableDeleted(TableDeletedEvent e) { Deleted.Add(e); return Task.CompletedTask; }
    public Task TableCapacityChanged(TableCapacityChangedEvent e) { CapacityChanged.Add(e); return Task.CompletedTask; }
}

/// <summary>
/// IBookingHubNotifier-шпион: контроллер зовёт его Notify-методы, а он строит те же event-объекты,
/// что и реальный BookingHubNotifier, и диспатчит их в FakeBookingHubClient. Так в одном месте —
/// и «контроллер попросил пушнуть», и «клиент получил».
/// </summary>
public sealed class RecordingBookingNotifier : IBookingHubNotifier
{
    public FakeBookingHubClient Client { get; }
    public RecordingBookingNotifier(FakeBookingHubClient client) => Client = client;

    /// <summary>Записанные смены статуса брони (у события нет локального hub-клиента — оно облако-only).</summary>
    public sealed record ReservationStatusRecord(
        Guid ReservationId, string TableNumber, ReservationStatus? OldStatus,
        ReservationStatus NewStatus, string? Reason, DateTime AtUtc);

    public List<ReservationStatusRecord> ReservationStatus { get; } = new();

    public Task NotifyTableStatusChangedAsync(string tableNumber, TableOverviewDto table, DateTime atUtc, CancellationToken ct = default)
    { Client.TableStatusChanged(new TableStatusChangedEvent(tableNumber, table, atUtc)); return Task.CompletedTask; }

    public Task NotifyTableCreatedAsync(string tableNumber, TableOverviewDto table, DateTime atUtc, CancellationToken ct = default)
    { Client.TableCreated(new TableCreatedEvent(tableNumber, table, atUtc)); return Task.CompletedTask; }

    public Task NotifyTableDeletedAsync(string tableNumber, DateTime atUtc, CancellationToken ct = default)
    { Client.TableDeleted(new TableDeletedEvent(tableNumber, atUtc)); return Task.CompletedTask; }

    public Task NotifyTableCapacityChangedAsync(string tableNumber, TableOverviewDto table, DateTime atUtc, CancellationToken ct = default)
    { Client.TableCapacityChanged(new TableCapacityChangedEvent(tableNumber, table, atUtc)); return Task.CompletedTask; }

    public Task NotifyReservationStatusChangedAsync(
        Guid reservationId, string tableNumber,
        ReservationStatus? oldStatus, ReservationStatus newStatus,
        string? reason, DateTime atUtc, CancellationToken ct = default)
    {
        ReservationStatus.Add(new ReservationStatusRecord(reservationId, tableNumber, oldStatus, newStatus, reason, atUtc));
        return Task.CompletedTask;
    }
}

/// <summary>System-Under-Test: свежая SQLite-БД + recording-нотификатор + OrderController.</summary>
public sealed class Sut : IDisposable
{
    public SqliteTestDb Db { get; }
    public FakeOrderHubClient Client { get; }
    public RecordingNotifier Notifier { get; }
    public OrderController Controller { get; }
    private int _numberSeq;

    public Sut()
    {
        Db = new SqliteTestDb();
        Client = new FakeOrderHubClient();
        Notifier = new RecordingNotifier(Client);
        Controller = new OrderController(Db.Db, Notifier);
    }
    public void Dispose() => Db.Dispose();

    /// <summary>Засеять заказ с одной позицией в заданных статусах. DishName=null => проекция
    /// LoadItem/LoadFull возьмёт имя из JOIN к Dish (проверяет резолв навигации MenuItem).
    /// Сидим в throwaway-контексте — контроллер прочитает заказ из БД свежим трекером.</summary>
    public (Order Order, OrderItem Item) SeedOrderWithItem(
        Guid dishId, short stationId, decimal unitPrice, int qty,
        OrderStatus orderStatus = OrderStatus.Accepted,
        OrderItemStatus itemStatus = OrderItemStatus.Accepted,
        int? course = null, short? seat = null,
        DateTime? createdAt = null)
    {
        var now = createdAt ?? DateTime.UtcNow;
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
                    Course = course,
                    Seat = seat,
                    Status = itemStatus,
                    CreatedAt = now,
                    UpdatedAt = now,
                }
            }
        };
        order.TotalAmount = order.Items.Where(i => i.Status != OrderItemStatus.Cancelled).Sum(i => i.UnitPrice * i.Qty);
        using (var seed = Db.NewSeedContext())
        {
            seed.Orders.Add(order);
            seed.SaveChanges();
        }
        return (order, order.Items[0]);
    }

    /// <summary>Засеять заказ с произвольным набором позиций (для CancelOrder: Served+Accepted и т.п.).</summary>
    public Order SeedOrderWithItems(params OrderItem[] items)
    {
        var now = DateTime.UtcNow;
        var order = new Order
        {
            OrderId = Guid.CreateVersion7(),
            Number = ++_numberSeq,
            Source = OrderSource.Hall,
            Status = OrderStatus.Accepted,
            OperationId = Guid.CreateVersion7(),
            CreatedAt = now,
            Items = items.ToList()
        };
        foreach (var i in order.Items) { i.OrderItemId = Guid.CreateVersion7(); i.CreatedAt = now; i.UpdatedAt = now; }
        order.TotalAmount = order.Items.Where(i => i.Status != OrderItemStatus.Cancelled).Sum(i => i.UnitPrice * i.Qty);
        using (var seed = Db.NewSeedContext())
        {
            seed.Orders.Add(order);
            seed.SaveChanges();
        }
        return order;
    }
}

/// <summary>Хелперы для разворачивания ActionResult{T} / IActionResult в код+значение.</summary>
public static class ResultExt
{
    public static int Status<T>(this ActionResult<T> r) => Status(r.Result);

    /// <summary>Перегрузка для действий, возвращающих IActionResult без тела (напр. DELETE → 204).
    /// NoContentResult — 204; NotFoundResult/BadRequestResult (без объекта) — 404/400.</summary>
    public static int Status(this IActionResult r) => r switch
    {
        OkObjectResult => 200,
        CreatedAtActionResult => 201,
        NoContentResult => 204,
        NotFoundObjectResult or NotFoundResult => 404,
        BadRequestObjectResult or BadRequestResult => 400,
        ConflictObjectResult => 409,
        ObjectResult o => o.StatusCode ?? 200,
        _ => 0
    };

    public static T? Value<T>(this ActionResult<T> r) => r.Result switch
    {
        OkObjectResult ok => (T?)ok.Value,
        CreatedAtActionResult ca => (T?)ca.Value,
        ObjectResult o => (T?)o.Value,
        _ => default
    };

    /// <summary>Разворачивает значение ActionResult{T} или бросает, если тела нет. Не зависит от
    /// возвращаемого значения Assert.NotNull (которого нет в xUnit) — поэтому var dto = result.Get&lt;T&gt;();</summary>
    public static T Get<T>(this ActionResult<T> r) where T : class
        => r.Value<T>() ?? throw new InvalidOperationException("ActionResult has no body value.");
}
