using Microsoft.AspNetCore.Mvc;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Infrastructure.Persistence.Helpers;
using Restaurant.Server.Controllers;
using Restaurant.Server.Hubs;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Server.Sync;

public sealed class LocalApi
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<LocalApi> _log;

    public LocalApi(IServiceScopeFactory scopes, ILogger<LocalApi> log)
    {
        _scopes = scopes;
        _log = log;
    }

    public async Task<MenuDto?> GetMenuAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var c = scope.ServiceProvider.GetRequiredService<MenuController>();
        var ar = await c.Get(ct);
        return Unwrap(ar).Value;
    }

    public async Task<OrderDto?> GetOrderAsync(Guid orderId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var c = scope.ServiceProvider.GetRequiredService<OrderController>();
        var ar = await c.GetById(orderId, ct);
        return Unwrap(ar).Value;
    }

    public async Task<TableReservationDto?> GetReservationAsync(Guid reservationId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var c = scope.ServiceProvider.GetRequiredService<BookingController>();
        var ar = await c.GetReservation(reservationId, ct);
        return Unwrap(ar).Value;
    }

    public async Task<IReadOnlyList<TableOverviewDto>> ListTablesAsync(DateTime? at, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var c = scope.ServiceProvider.GetRequiredService<BookingController>();
        var ar = await c.ListTables(at, ct);
        return Unwrap(ar).Value ?? Array.Empty<TableOverviewDto>();
    }

    public async Task<Result<AvailabilityResultDto>> CheckAvailabilityAsync(
        string tableNumber, DateTime from, DateTime to, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var c = scope.ServiceProvider.GetRequiredService<BookingController>();
        var ar = await c.CheckAvailability(tableNumber, from, to, ct);
        var u = Unwrap(ar);
        return new Result<AvailabilityResultDto>(u.Value, u.ErrorCode, u.Message);
    }

    // Создание онлайн-заказа. Source = Online. Идемпотентность по OperationId.
    public async Task<Result<OrderDto>> CreateOnlineOrderAsync(CreateOrderRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return Result<OrderDto>.Fail("bad_request", "OperationId is required.");
        if (req.Items is null || req.Items.Count == 0)
            return Result<OrderDto>.Fail("bad_request", "Order must contain at least one item.");
        if (req.Items.Any(i => i.Qty < 1))
            return Result<OrderDto>.Fail("bad_request", "Qty must be >= 1 for every item.");

        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = scope.ServiceProvider.GetRequiredService<IOrderHubNotifier>();

        // Идемпотентность: повтор OperationId => вернуть уже созданный.
        var existingId = await db.Orders.AsNoTracking()
            .Where(o => o.OperationId == req.OperationId)
            .Select(o => o.OrderId).FirstOrDefaultAsync(ct);
        if (existingId != Guid.Empty)
            return Result<OrderDto>.Ok(await LoadFullAsync(db, existingId, ct));

        Guid? tableId = null;
        if (!string.IsNullOrWhiteSpace(req.TableNumber))
        {
            var table = await db.RestaurantTables.AsNoTracking()
                .Where(t => t.Number == req.TableNumber)
                .Select(t => new { t.RestaurantTableId }).FirstOrDefaultAsync(ct);
            if (table is null)
                return Result<OrderDto>.Fail("not_found", $"Table '{req.TableNumber}' not found.");
            tableId = table.RestaurantTableId;
        }

        var itemIds = req.Items.Select(i => i.MenuItemId).Distinct().ToList();
        var dishes = await ResolveDishesAsync(db, itemIds, ct);
        var missing = itemIds.Except(dishes.Keys).ToList();
        if (missing.Count != 0)
            return Result<OrderDto>.Fail("not_found", $"Menu items not found: {string.Join(", ", missing)}.");

        var stopped = await db.StopList.AsNoTracking()
            .Where(s => itemIds.Contains(s.MenuItemId))
            .Select(s => s.MenuItemId).ToListAsync(ct);
        var unavailable = dishes.Where(kv => !kv.Value.IsAvailable).Select(kv => kv.Key).ToList();
        if (stopped.Count != 0 || unavailable.Count != 0)
            return Result<OrderDto>.Fail("conflict", "Some items are unavailable.");

        using var tx = await db.Database.BeginTransactionAsync(ct);
        var maxNumber = await db.Orders.AsNoTracking()
            .MaxAsync(o => (int?)o.Number, ct) ?? 0;

        var now = DateTime.UtcNow;
        var order = new Order
        {
            OrderId = Guid.CreateVersion7(),
            Number = maxNumber + 1,
            TableId = tableId,
            Covers = req.Covers,
            Source = OrderSource.Online,          // <-- единственное отличие от OrderController.Create
            Status = OrderStatus.Accepted,
            CreatedBy = null,
            TotalAmount = 0m,
            OperationId = req.OperationId,
            CreatedAt = now,
            Items = new()
        };

        foreach (var ri in req.Items)
        {
            var s = dishes[ri.MenuItemId];
            order.Items.Add(new OrderItem
            {
                OrderItemId = Guid.CreateVersion7(),
                MenuItemId = ri.MenuItemId,
                StationId = s.StationId,
                DishName = s.Name,
                UnitPrice = s.UnitPrice,
                Qty = ri.Qty,
                Course = ri.Course,
                Seat = ri.Seat,
                Notes = ri.Notes,
                Status = OrderItemStatus.Accepted,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        RecomputeTotal(order);
        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = await LoadFullAsync(db, order.OrderId, ct);
        // Нотификация локальным клиентам (KDS/официанты) — как из контроллера.
        await notifier.NotifyOrderCreatedAsync(order.OrderId, dto!, now);

        return Result<OrderDto>.Ok(dto);
    }

    // Смена статуса заказа — переиспользует OrderController.SetOrderStatus (валидация переходов,
    // идемпотентность, нотификация хаба). Через контроллер — чтобы декоратор нотификатора
    // автоматически перехватил смену и продублировал её в облако (outbox + WS).
    public async Task<Result<OrderDto>> SetOrderStatusAsync(
        Guid orderId, OrderStatus status, Guid operationId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var c = scope.ServiceProvider.GetRequiredService<OrderController>();
        var ar = await c.SetOrderStatus(orderId,
            new SetOrderStatusRequest(status, operationId == Guid.Empty ? null : operationId), ct);
        var u = Unwrap(ar);
        return new Result<OrderDto>(u.Value, u.ErrorCode, u.Message);
    }

    // Бронирование — переиспользует BookingController.Reserve (валидация, идемпотентность,
    // проверка пересечений, нотификация хаба).
    public async Task<Result<TableReservationDto>> ReserveAsync(
        string tableNumber, CreateReservationRequest req, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var c = scope.ServiceProvider.GetRequiredService<BookingController>();
        var ar = await c.Reserve(tableNumber, req, ct);
        var u = Unwrap(ar);
        return new Result<TableReservationDto>(u.Value, u.ErrorCode, u.Message);
    }

    public async Task EnqueueOutboxAsync(string type, string dataJson, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.OutboxEvents.Add(new OutboxEvent
        {
            OutboxEventId = Guid.CreateVersion7(),
            Type = type,
            DataJson = dataJson,
            OccurredAt = DateTime.UtcNow,
            Status = OutboxStatus.Pending,
            Attempts = 0,
        });
        await db.SaveChangesAsync(ct);
    }
    private static async Task<OrderDto?> LoadFullAsync(AppDbContext db, Guid orderId, CancellationToken ct)
        => await db.Orders.AsNoTracking()
            .Where(o => o.OrderId == orderId)
            .Select(o => new OrderDto(
                o.OrderId, o.Number,
                o.Table != null ? o.Table.Number : null,
                o.TableId, o.Covers, o.Source, o.Status, o.CreatedBy,
                o.TotalAmount, o.OperationId, o.CreatedAt, o.ClosedAt, o.CancelReason,
                o.Items.OrderBy(i => i.Course).ThenBy(i => i.CreatedAt)
                    .Select(i => new OrderItemDto(
                        i.OrderItemId, i.OrderId, i.MenuItemId,
                        i.DishName ?? i.MenuItem.Name,
                        i.StationId, i.Station.Code,
                        i.UnitPrice, i.Qty, i.Course, i.Seat, i.Notes,
                        i.Status, i.AcceptedAt, i.ReadyAt, i.ServedAt, i.CancelledAt, i.CancelReason,
                        i.CreatedAt, i.UpdatedAt, i.OperationId
                    )).ToList()))
            .FirstOrDefaultAsync(ct);

    private static async Task<Dictionary<Guid, DishSnapshot>> ResolveDishesAsync(
        AppDbContext db, IReadOnlyCollection<Guid> menuItemIds, CancellationToken ct)
    {
        var dishes = await db.Dishes.AsNoTracking()
            .Include(d => d.MenuOverride)
            .Where(d => menuItemIds.Contains(d.DishId))
            .ToListAsync(ct);
        var stations = await db.PreparationStations.AsNoTracking()
            .ToDictionaryAsync(s => s.Code, ct);
        var snap = new Dictionary<Guid, DishSnapshot>(dishes.Count);
        foreach (var d in dishes)
        {
            var code = EnumMapping.GetCode(d.Station);
            var stationId = stations.TryGetValue(code, out var st) ? st.Id : (short)1;
            var price = d.MenuOverride != null ? (d.MenuOverride.LocalPrice ?? d.BasePrice) : d.BasePrice;
            var available = d.MenuOverride == null || d.MenuOverride.IsAvailable;
            snap[d.DishId] = new DishSnapshot(d.Name, stationId, price, available);
        }
        return snap;
    }

    private static void RecomputeTotal(Order order)
        => order.TotalAmount = order.Items
            .Where(i => i.Status != OrderItemStatus.Cancelled)
            .Sum(i => i.UnitPrice * i.Qty);

    private sealed record DishSnapshot(string Name, short StationId, decimal UnitPrice, bool IsAvailable);

    private static Unwrapped<T> Unwrap<T>(ActionResult<T> ar) where T : class
    {
        // ActionResult<T>: если Result задан — результат; иначе Value (неявный возврат DTO).
        var result = ar.Result;
        if (result is null) return new(ar.Value, true, null, null);

        return result switch
        {
            OkObjectResult ok => new((T)ok.Value!, true, null, null),
            CreatedAtActionResult created => new((T)created.Value!, true, null, null),
            CreatedResult cr => new((T)cr.Value!, true, null, null),
            NotFoundObjectResult nf => new(null, false, "not_found", nf.Value?.ToString()),
            NotFoundResult => new(null, false, "not_found", null),
            BadRequestObjectResult br => new(null, false, "bad_request", br.Value?.ToString()),
            BadRequestResult => new(null, false, "bad_request", null),
            ConflictObjectResult cf => new(null, false, "conflict", cf.Value?.ToString()),
            ConflictResult => new(null, false, "conflict", null),
            UnauthorizedObjectResult u => new(null, false, "unauthorized", u.Value?.ToString()),
            ObjectResult obj => new(obj.Value is T t ? t : null,
                obj.StatusCode is >= 200 and < 300,
                ErrorCodeFor(obj.StatusCode ?? 500),
                obj.Value?.ToString()),
            StatusCodeResult sc => new(null, sc.StatusCode is >= 200 and < 300,
                ErrorCodeFor(sc.StatusCode), null),
            _ => new(null, false, "internal", result.GetType().Name)
        };
    }

    private static string ErrorCodeFor(int statusCode) => statusCode switch
    {
        404 => "not_found",
        400 => "bad_request",
        409 => "conflict",
        401 or 403 => "unauthorized",
        _ => "internal"
    };

    private readonly record struct Unwrapped<T>(T? Value, bool Success, string? ErrorCode, string? Message) where T : class;
}

public sealed record Result<T>(T? Value, string? ErrorCode, string? Message)
{
    public bool Success => ErrorCode is null;
    public static Result<T> Ok(T value) => new(value, null, null);
    public static Result<T> Fail(string code, string message) => new(default!, code, message);
}