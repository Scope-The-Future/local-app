using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Infrastructure.Persistence.Helpers;
using Restaurant.Server.Hubs;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("api")]
public sealed class OrderController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IOrderHubNotifier _notifier;

    public OrderController(AppDbContext db, IOrderHubNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    // POST /api/orders
    [HttpPost("orders")]
    public async Task<ActionResult<OrderDto>> Create([FromBody] CreateOrderRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId is required.");
        if (req.Items is null || req.Items.Count == 0)
            return BadRequest("Order must contain at least one item.");
        if (req.Items.Any(i => i.Qty < 1))
            return BadRequest("Qty must be >= 1 for every item.");

        // Идемпотентность: повтор того же OperationId => вернуть уже созданный заказ (200, не 201).
        var existingId = await _db.Orders.AsNoTracking()
            .Where(o => o.OperationId == req.OperationId)
            .Select(o => o.OrderId)
            .FirstOrDefaultAsync(ct);
        if (existingId != Guid.Empty)
            return Ok(await LoadFullAsync(existingId, ct));

        // Резолв стола по Number (если задан). null => навынос (TableId = null).
        Guid? tableId = null;
        if (!string.IsNullOrWhiteSpace(req.TableNumber))
        {
            var table = await _db.RestaurantTables.AsNoTracking()
                .Where(t => t.Number == req.TableNumber)
                .Select(t => new { t.RestaurantTableId })
                .FirstOrDefaultAsync(ct);
            if (table is null)
                return NotFound($"Table '{req.TableNumber}' not found.");
            tableId = table.RestaurantTableId;
        }

        // Снапшоты блюд: одним заходом на весь заказ грузим Dish + MenuOverride, станции, стоп-лист.
        var itemIds = req.Items.Select(i => i.MenuItemId).Distinct().ToList();
        var dishes = await ResolveDishesAsync(itemIds, ct);
        var missing = itemIds.Except(dishes.Keys).ToList();
        if (missing.Count != 0)
            return NotFound($"Menu items not found: {string.Join(", ", missing)}.");

        // Доступность: стоп-лист ИЛИ MenuOverride.IsAvailable == false => нельзя заказать.
        var stopped = await _db.StopList.AsNoTracking()
            .Where(s => itemIds.Contains(s.MenuItemId))
            .Select(s => s.MenuItemId).ToListAsync(ct);
        var unavailable = dishes.Where(kv => !kv.Value.IsAvailable).Select(kv => kv.Key).ToList();
        if (stopped.Count != 0 || unavailable.Count != 0)
            return Conflict(new
            {
                message = "Some items are unavailable.",
                stopped,
                unavailable
            });

        using var tx = await _db.Database.BeginTransactionAsync(ct);

        var maxNumber = await _db.Orders.AsNoTracking()
            .MaxAsync(o => (int?)o.Number, ct) ?? 0;

        var now = DateTime.UtcNow;
        var order = new Order
        {
            OrderId = Guid.CreateVersion7(),
            Number = maxNumber + 1,
            TableId = tableId,
            Covers = req.Covers,
            Source = OrderSource.Hall,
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

        _db.Orders.Add(order);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // Создание заказа — отдельное событие (не OrderStatusChanged): клиенты создают заказы,
        // а не меняют статусы. Пушим полный заказ — дисплей добавит карточку без доп. GET.
        // Идемпотентный повтор (existingId выше) сюда не доходит => нотификации не дублируется.
        var dto = await LoadFullAsync(order.OrderId, ct);
        await _notifier.NotifyOrderCreatedAsync(order.OrderId, dto!, now);
        return CreatedAtAction(nameof(GetById), new { orderId = order.OrderId }, dto);
    }

    // GET /api/orders?status=...&source=...
    // Список без позиций (OrderSummaryDto); фильтр опциональный, сортировка по CreatedAt desc
    [HttpGet("orders")]
    public async Task<ActionResult<IReadOnlyList<OrderSummaryDto>>> List(
        [FromQuery] OrderStatus? status,
        [FromQuery] OrderSource? source,
        CancellationToken ct)
    {
        var q = _db.Orders.AsNoTracking()
            .Where(o => status == null || o.Status == status)
            .Where(o => source == null || o.Source == source)
            .OrderByDescending(o => o.CreatedAt)
            .Select(o => new OrderSummaryDto(
                o.OrderId, o.Number,
                o.Table != null ? o.Table.Number : null,
                o.TableId, o.Covers, o.Source, o.Status, o.CreatedBy,
                o.TotalAmount, o.OperationId, o.CreatedAt, o.ClosedAt, o.CancelReason,
                o.Items.Count));

        var list = await q.ToListAsync(ct);
        return Ok(list);
    }

    // GET /api/orders/{orderId} — полный заказ с позициями.
    [HttpGet("orders/{orderId}")]
    public async Task<ActionResult<OrderDto>> GetById(Guid orderId, CancellationToken ct)
    {
        var dto = await LoadFullAsync(orderId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // POST /api/orders/{orderId}/cancel — отмена заказа. Отменяет все позиции, кроме Served/Cancelled
    // (поданное уже съели). Paid отменять нельзя. Пересчёт TotalAmount по непогашенным (Served)
    [HttpPost("orders/{orderId}/cancel")]
    public async Task<ActionResult<OrderDto>> CancelOrder(
        Guid orderId, [FromBody] CancelRequest req, CancellationToken ct)
    {
        var order = await _db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null) return NotFound("Order not found.");
        if (order.Status == OrderStatus.Cancelled) return Conflict("Order already cancelled.");
        if (order.Status == OrderStatus.Paid) return Conflict("Cannot cancel a paid order.");

        var now = DateTime.UtcNow;
        order.Status = OrderStatus.Cancelled;
        order.ClosedAt = now;
        order.CancelReason = req.Reason;
        foreach (var i in order.Items.Where(i => i.Status is not (OrderItemStatus.Served or OrderItemStatus.Cancelled)))
        {
            i.Status = OrderItemStatus.Cancelled;
            i.CancelledAt = now;
            i.CancelReason = req.Reason;
            i.UpdatedAt = now;
        }
        RecomputeTotal(order);

        await _db.SaveChangesAsync(ct);

        // Отмена — отдельное событие (не OrderStatusChanged): терминальное действие со своим эндпоинтом,
        // Reason и семантикой «снять/пометить карточку». Пушим полный отменённый заказ.
        var dto = await LoadFullAsync(orderId, ct);
        await _notifier.NotifyOrderCancelledAsync(order.OrderId, dto!, req.Reason, now);
        return Ok(dto);
    }

    // POST /api/orders/{orderId}/items — добавить позицию в отправленный заказ.
    // item-level OperationId (идемпотентность дополнения): повтор того же ключа => вернуть существующую.
    // После SaveChanges пушит OrderItemsAdded через хаб — клиенты (дисплей) сразу видят новую позицию.
    [HttpPost("orders/{orderId}/items")]
    public async Task<ActionResult<OrderItemDto>> AddItem(
        Guid orderId, [FromBody] AddOrderItemRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId is required.");
        if (req.Item is null || req.Item.Qty < 1)
            return BadRequest("Item with Qty>=1 is required.");

        var order = await _db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null) return NotFound("Order not found.");
        if (order.Status is OrderStatus.Cancelled or OrderStatus.Paid)
            return Conflict("Cannot add items to a cancelled or paid order.");

        // Идемпотентность: повтор OperationId => вернуть уже добавленную позицию (200), без нотификации.
        var existing = order.Items.FirstOrDefault(i => i.OperationId == req.OperationId);
        if (existing is not null)
            return Ok(await LoadItemAsync(existing.OrderItemId, ct));

        var dishes = await ResolveDishesAsync(new[] { req.Item.MenuItemId }, ct);
        if (!dishes.TryGetValue(req.Item.MenuItemId, out var s))
            return NotFound("Menu item not found.");
        if (!s.IsAvailable)
            return Conflict("Item is not available.");
        if (await _db.StopList.AsNoTracking().AnyAsync(sl => sl.MenuItemId == req.Item.MenuItemId, ct))
            return Conflict("Item is in the stop-list.");

        var now = DateTime.UtcNow;
        var item = new OrderItem
        {
            OrderItemId = Guid.CreateVersion7(),
            OrderId = order.OrderId,
            MenuItemId = req.Item.MenuItemId,
            StationId = s.StationId,
            DishName = s.Name,
            UnitPrice = s.UnitPrice,
            Qty = req.Item.Qty,
            Course = req.Item.Course,
            Seat = req.Item.Seat,
            Notes = req.Item.Notes,
            Status = OrderItemStatus.Accepted,
            CreatedAt = now,
            UpdatedAt = now,
            OperationId = req.OperationId,
        };
        _db.Add(item);
        RecomputeTotal(order);

        await _db.SaveChangesAsync(ct);

        // Нотификация: позиция добавлена и сумма пересчитана — пушим всем клиентам хаба.
        var addedDto = await LoadItemAsync(item.OrderItemId, ct);
        await _notifier.NotifyOrderItemsAddedAsync(
            order.OrderId, new[] { addedDto! }, order.TotalAmount, now);

        return CreatedAtAction(nameof(GetItemById), new { itemId = item.OrderItemId }, addedDto);
    }

    // PATCH /api/order-items/{itemId} — правка qty/course/seat/notes (null = «не менять»)
    [HttpPatch("order-items/{itemId}")]
    public async Task<ActionResult<OrderItemDto>> UpdateItem(
        Guid itemId, [FromBody] UpdateOrderItemRequest req, CancellationToken ct)
    {
        var item = await _db.OrderItems.FirstOrDefaultAsync(i => i.OrderItemId == itemId, ct);
        if (item is null) return NotFound("Order item not found.");
        if (item.Status != OrderItemStatus.Accepted)
            return Conflict("Item can only be edited while in Accepted.");

        if (req.Qty is { } qty)
        {
            if (qty < 1) return BadRequest("Qty must be >= 1.");
            item.Qty = qty;
        }
        if (req.Course is { } course) item.Course = course;
        if (req.Seat is { } seat) item.Seat = seat;
        if (req.Notes is not null) item.Notes = req.Notes;
        item.UpdatedAt = DateTime.UtcNow;

        // Пересчёт TotalAmount заказа (qty мог измениться).
        var order = await _db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == item.OrderId, ct);
        if (order is not null) RecomputeTotal(order);

        await _db.SaveChangesAsync(ct);
        return Ok(await LoadItemAsync(itemId, ct));
    }

    // POST /api/order-items/{itemId}/cancel — отмена позиции (только не Served/Cancelled)
    // Отменённая позиция выходит из TotalAmount заказа
    [HttpPost("order-items/{itemId}/cancel")]
    public async Task<ActionResult<OrderItemDto>> CancelItem(
        Guid itemId, [FromBody] CancelRequest req, CancellationToken ct)
    {
        var item = await _db.OrderItems.FirstOrDefaultAsync(i => i.OrderItemId == itemId, ct);
        if (item is null) return NotFound("Order item not found.");
        if (item.Status is OrderItemStatus.Served) return Conflict("Served item cannot be cancelled.");
        if (item.Status is OrderItemStatus.Cancelled) return Conflict("Item already cancelled.");

        var oldStatus = item.Status;
        var now = DateTime.UtcNow;
        item.Status = OrderItemStatus.Cancelled;
        item.CancelledAt = now;
        item.CancelReason = req.Reason;
        item.UpdatedAt = now;

        var order = await _db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == item.OrderId, ct);
        if (order is not null) RecomputeTotal(order);

        await _db.SaveChangesAsync(ct);

        // Пушим OrderItemStatusChanged(Cancelled), чтобы все дисплеи убрали карточку
        // (без этого отмена видна только на инициировавшем её дисплее).
        await _notifier.NotifyItemStatusChangedAsync(item.OrderId, itemId, oldStatus, OrderItemStatus.Cancelled, now);

        // Отмена могла завершить заказ (последняя активная позиция снята) —
        // пробуем продвинуть статус ЗАКАЗА (нотификация внутри, если продвинулся).
        await TryAdvanceOrderStatusAsync(item.OrderId, now, ct);

        return Ok(await LoadItemAsync(itemId, ct));
    }

    // GET /api/order-items/{itemId} — одна позиция (цель CreatedAtAction из AddItem)
    [HttpGet("order-items/{itemId}")]
    public async Task<ActionResult<OrderItemDto>> GetItemById(Guid itemId, CancellationToken ct)
    {
        var dto = await LoadItemAsync(itemId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // === НОВОЕ: POST /api/order-items/{itemId}/status — смена статуса позиции (дисплей кухни). ===
    // Accepted → InProgress (AcceptedAt), InProgress → Ready (ReadyAt), Ready → Served (ServedAt).
    // Назад/скачок → 409. Cancelled — через /cancel. После SaveChanges пушит OrderItemStatusChanged
    // через хаб (await => нотификация гарантированно уходит до ответа на запрос).
    [HttpPost("order-items/{itemId}/status")]
    public async Task<ActionResult<OrderItemDto>> SetItemStatus(
        Guid itemId, [FromBody] SetOrderItemStatusRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId must not be empty when provided.");

        var item = await _db.OrderItems.FirstOrDefaultAsync(i => i.OrderItemId == itemId, ct);
        if (item is null) return NotFound("Order item not found.");
        if (item.Status is OrderItemStatus.Cancelled)
            return Conflict("Cancelled item status cannot be changed.");

        // Идемпотентность: уже в запрошенном статусе => вернуть текущее (200), без нотификации.
        if (item.Status == req.Status)
            return Ok(await LoadItemAsync(itemId, ct));

        // Только вперёд по жизненному циклу.
        var allowed = (item.Status, req.Status) switch
        {
            (OrderItemStatus.Accepted, OrderItemStatus.InProgress) => true,
            (OrderItemStatus.InProgress, OrderItemStatus.Ready) => true,
            (OrderItemStatus.Ready, OrderItemStatus.Served) => true,
            _ => false,
        };
        if (!allowed)
            return Conflict($"Transition {item.Status} → {req.Status} is not allowed.");

        var oldStatus = item.Status;
        var now = DateTime.UtcNow;
        item.Status = req.Status;
        item.UpdatedAt = now;
        if (req.Status == OrderItemStatus.InProgress) item.AcceptedAt ??= now;
        if (req.Status == OrderItemStatus.Ready) item.ReadyAt ??= now;
        if (req.Status == OrderItemStatus.Served) item.ServedAt ??= now;

        await _db.SaveChangesAsync(ct);

        // Один запрос → статус сохранён И нотификация отправлена (await = гарантия отправки до ответа).
        await _notifier.NotifyItemStatusChangedAsync(item.OrderId, itemId, oldStatus, req.Status, now);

        // Кухня двигает позиции, а не заказ: статус ЗАКАЗА выводим из позиций
        // (готовится/готов/выдан) — иначе облако и сайт никогда не узнают о прогрессе.
        await TryAdvanceOrderStatusAsync(item.OrderId, now, ct);

        return Ok(await LoadItemAsync(itemId, ct));
    }

    // New → Accepted → Cooking → Ready → Served → Paid (Paid проставляет ClosedAt).
    // Назад/скачок → 409. После SaveChanges пушит OrderStatusChanged через хаб.
    [HttpPost("orders/{orderId}/status")]
    public async Task<ActionResult<OrderDto>> SetOrderStatus(
        Guid orderId, [FromBody] SetOrderStatusRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId must not be empty when provided.");

        var order = await _db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null) return NotFound("Order not found.");
        if (order.Status is OrderStatus.Cancelled)
            return Conflict("Cancelled order status cannot be changed.");

        // Идемпотентность: уже в запрошенном статусе => вернуть текущее (200), без нотификации.
        if (order.Status == req.Status)
            return Ok(await LoadFullAsync(orderId, ct));

        var allowed = (order.Status, req.Status) switch
        {
            (OrderStatus.New, OrderStatus.Accepted) => true,
            (OrderStatus.Accepted, OrderStatus.Cooking) => true,
            (OrderStatus.Cooking, OrderStatus.Ready) => true,
            (OrderStatus.Ready, OrderStatus.Served) => true,
            (OrderStatus.Served, OrderStatus.Paid) => true,
            _ => false,
        };
        if (!allowed)
            return Conflict($"Transition {order.Status} → {req.Status} is not allowed.");

        var oldStatus = order.Status;
        var now = DateTime.UtcNow;
        order.Status = req.Status;
        if (req.Status is OrderStatus.Paid)
            order.ClosedAt = now;

        await _db.SaveChangesAsync(ct);

        await _notifier.NotifyOrderStatusChangedAsync(orderId, oldStatus, req.Status, now);

        return Ok(await LoadFullAsync(orderId, ct));
    }

    private async Task<Dictionary<Guid, DishSnapshot>> ResolveDishesAsync(
        IReadOnlyCollection<Guid> menuItemIds, CancellationToken ct)
    {
        var dishes = await _db.Dishes.AsNoTracking()
            .Include(d => d.MenuOverride)
            .Where(d => menuItemIds.Contains(d.DishId))
            .ToListAsync(ct);

        var stations = await _db.PreparationStations.AsNoTracking()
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

    private sealed record DishSnapshot(string Name, short StationId, decimal UnitPrice, bool IsAvailable);

    private async Task<OrderDto?> LoadFullAsync(Guid orderId, CancellationToken ct)
        => await _db.Orders.AsNoTracking()
            .Where(o => o.OrderId == orderId)
            .Select(o => new OrderDto(
                o.OrderId, o.Number,
                o.Table != null ? o.Table.Number : null,
                o.TableId, o.Covers, o.Source, o.Status, o.CreatedBy,
                o.TotalAmount, o.OperationId, o.CreatedAt, o.ClosedAt, o.CancelReason,
                o.Items
                    .OrderBy(i => i.Course)
                    .ThenBy(i => i.CreatedAt)
                    .Select(i => new OrderItemDto(
                        i.OrderItemId, i.OrderId, i.MenuItemId,
                        i.DishName ?? i.MenuItem.Name,
                        i.StationId, i.Station.Code,
                        i.UnitPrice, i.Qty, i.Course, i.Seat, i.Notes,
                        i.Status, i.AcceptedAt, i.ReadyAt, i.ServedAt, i.CancelledAt, i.CancelReason,
                        i.CreatedAt, i.UpdatedAt, i.OperationId
                    )).ToList()))
            .FirstOrDefaultAsync(ct);

    // Одна позиция с JOIN'ами к MenuItem/Station
    private async Task<OrderItemDto?> LoadItemAsync(Guid itemId, CancellationToken ct)
        => await _db.OrderItems.AsNoTracking()
            .Where(i => i.OrderItemId == itemId)
            .Select(i => new OrderItemDto(
                i.OrderItemId, i.OrderId, i.MenuItemId,
                i.DishName ?? i.MenuItem.Name,
                i.StationId, i.Station.Code,
                i.UnitPrice, i.Qty, i.Course, i.Seat, i.Notes,
                i.Status, i.AcceptedAt, i.ReadyAt, i.ServedAt, i.CancelledAt, i.CancelReason,
                i.CreatedAt, i.UpdatedAt, i.OperationId
            )).FirstOrDefaultAsync(ct);

    // TotalAmount = сумма по непогашенным позициям (отменённые не считаются)
    private static void RecomputeTotal(Order order)
        => order.TotalAmount = order.Items
            .Where(i => i.Status != OrderItemStatus.Cancelled)
            .Sum(i => i.UnitPrice * i.Qty);

    // === Статус ЗАКАЗА из статусов позиций ===
    // Кухня/официанты двигают ТОЛЬКО позиции (order-items/{id}/status); эндпоинт
    // orders/{id}/status никто не вызывает. Без вывода статуса заказа из позиций
    // order.status_changed никогда не эмитится → облако и сайт не видят прогресс
    // («заказ вечно Передан на кухню»). Правило только-вперёд; смешанное состояние
    // (часть позиций Ready, часть Accepted) статус заказа не трогает.
    private static readonly OrderStatus[] OrderStatusRank =
        { OrderStatus.New, OrderStatus.Accepted, OrderStatus.Cooking, OrderStatus.Ready, OrderStatus.Served };

    private async Task TryAdvanceOrderStatusAsync(Guid orderId, DateTime now, CancellationToken ct)
    {
        var order = await _db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null) return;
        if (order.Status is OrderStatus.Cancelled or OrderStatus.Paid) return;

        var target = DerivedOrderStatus(order.Items);
        if (target is null) return;
        if (Array.IndexOf(OrderStatusRank, target) <= Array.IndexOf(OrderStatusRank, order.Status)) return;

        var oldStatus = order.Status;
        order.Status = target.Value;
        await _db.SaveChangesAsync(ct);

        // Через декоратор: хаб (дисплеи) + outbox + WS-push в облако (order.status_changed).
        await _notifier.NotifyOrderStatusChangedAsync(orderId, oldStatus, target.Value, now);
    }

    private static OrderStatus? DerivedOrderStatus(IReadOnlyCollection<OrderItem> items)
    {
        var active = items
            .Where(i => i.Status is not (OrderItemStatus.Served or OrderItemStatus.Cancelled))
            .ToList();
        if (active.Count == 0)
            // Всё закрыто: выдан, если хоть что-то подали; полностью отменённый заказ
            // остаётся как есть (закрытие по отмене — прерогатива CancelOrder).
            return items.Any(i => i.Status == OrderItemStatus.Served) ? OrderStatus.Served : null;
        if (active.Any(i => i.Status == OrderItemStatus.InProgress)) return OrderStatus.Cooking;
        if (active.All(i => i.Status == OrderItemStatus.Ready)) return OrderStatus.Ready;
        return null;
    }
}