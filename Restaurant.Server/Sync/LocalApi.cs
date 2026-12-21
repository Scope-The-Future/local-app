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

    // ЧТЕНИЕ

    public async Task<MenuDto?> GetMenuAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var c = scope.ServiceProvider.GetRequiredService<MenuController>();
        var ar = await c.Get(ct);
        return Unwrap(ar).Value;
    }

    /// <summary>
    /// Items для MenuSnapshot: поля каталога + точечный слой (is_available/local_price/
    /// stop_list/modifier_options), который ждёт menu-service (normalize_snapshot).
    /// null — нет активного меню (снапшот не отправляем). Пустой список — меню есть, но
    /// блюд нет: menu-service отвергает items=[] (invalid_menu), поэтому снапшот тоже
    /// не отправляем (вызывающий решает, отвечать ли ошибкой).
    /// </summary>
    public async Task<IReadOnlyList<MenuSnapshotItemDto>?> GetMenuSnapshotItemsAsync(CancellationToken ct)
    {
        var menu = await GetMenuAsync(ct);
        if (menu is null) return null;

        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Каталог: та же выборка, что MenuController.Get (Approved, по категории/имени).
        var dishes = await db.Dishes.AsNoTracking()
            .Where(d => d.Status == PublicationStatus.Approved)
            .OrderBy(d => d.Category).ThenBy(d => d.Name)
            .Select(d => new
            {
                d.DishId, d.Code, d.Name, d.NameEn, d.Description,
                d.ItemType, d.Category, d.Station, d.Status,
                d.BasePrice, d.VatRate, d.PaymentSubject,
                d.AgeRestriction, d.AbvPercent, d.CookTimeMin, d.ImageKey,
                d.Allergens, d.MayContain, d.Additives, d.Tags,
                d.ContainsGmo, d.IsChildrenMenu, d.CanDeliver,
                d.Version, d.UpdatedAt,
                Groups = d.DishModifierGroups.Select(dmg => dmg.ModifierGroupId).ToList()
            })
            .ToListAsync(ct);

        if (dishes.Count == 0) return Array.Empty<MenuSnapshotItemDto>();

        // Точечный слой: три плоских запроса (overrides, стоп-лист, опции модификаторов)
        // — без коррелированных подзапросов (совместимо и с Npgsql, и с SQLite-тестами).
        var overrides = await db.MenuOverrides.AsNoTracking()
            .Select(o => new { o.DishId, o.IsAvailable, o.LocalPrice })
            .ToListAsync(ct);
        var overrideByDish = overrides.ToDictionary(o => o.DishId);

        var stopped = await db.StopList.AsNoTracking()
            .Select(s => s.MenuItemId)
            .ToListAsync(ct);
        var stoppedSet = new HashSet<Guid>(stopped);

        var options = await (
            from dmg in db.DishModifierGroups.AsNoTracking()
            join o in db.ModifierOptions.AsNoTracking() on dmg.ModifierGroupId equals o.ModifierGroupId
            where dmg.Dish.Status == PublicationStatus.Approved
            orderby o.Group.Name, o.Name
            select new
            {
                dmg.DishId,
                o.ModifierOptionId,
                o.ModifierGroupId,
                o.Name,
                o.PriceDelta,
                o.AddsAllergens
            })
            .ToListAsync(ct);
        var optionsByDish = options
            .GroupBy(o => o.DishId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<MenuSnapshotModifierOptionDto>)g.Select(o => new MenuSnapshotModifierOptionDto(
                    o.ModifierOptionId, o.ModifierGroupId, o.Name, o.PriceDelta, o.AddsAllergens)).ToList());

        return dishes.Select(d => new MenuSnapshotItemDto(
            d.DishId, d.Code, d.Name, d.NameEn, d.Description,
            d.ItemType, d.Category, d.Station, d.Status,
            d.BasePrice, d.VatRate, d.PaymentSubject,
            d.AgeRestriction, d.AbvPercent, d.CookTimeMin, d.ImageKey,
            d.Allergens, d.MayContain, d.Additives, d.Tags,
            d.ContainsGmo, d.IsChildrenMenu, d.CanDeliver,
            d.Version, d.UpdatedAt, d.Groups,
            overrideByDish.TryGetValue(d.DishId, out var ov) ? ov.IsAvailable : true,
            overrideByDish.TryGetValue(d.DishId, out ov) ? ov.LocalPrice : null,
            stoppedSet.Contains(d.DishId),
            optionsByDish.TryGetValue(d.DishId, out var opts) ? opts : Array.Empty<MenuSnapshotModifierOptionDto>()
        )).ToList();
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

    // ЗАПИСЬ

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

    // WS-инициируемое бронирование
    //
    // Reimplemented (как CreateOnlineOrderAsync), а не через BookingController.Reserve/Cancel:
    // 1) уведомление о состоянии стола в контроллере строится коррелированным подзапросом
    //    (EF транслирует в APPLY — несовместимо с SQLite тестовой среды, а на WS-пути нам нужен
    //    предсказуемый лёгкий overview для пуша);
    // 2) WS-путь должен быть идемпотентен для ретраев шлюза (повтор отмены => успех, а не 409).
    // Контроллер остаётся каноничным путём мэтра-д (HTTP); логика зеркалируется 1:1.

    /// <summary>Онлайн-бронь: валидация + идемпотентность + пересечение окон + пуш.</summary>
    public async Task<Result<TableReservationDto>> ReserveForGatewayAsync(
        string tableNumber, CreateReservationRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return Result<TableReservationDto>.Fail("bad_request", "OperationId is required.");
        if (req.DurationMinutes <= 0)
            return Result<TableReservationDto>.Fail("bad_request", "DurationMinutes must be > 0.");
        // Зеркало ограничений BookingController (MinReservationHours=1, MaxReservationHours=12).
        if (req.DurationMinutes < 60 || req.DurationMinutes > 720)
            return Result<TableReservationDto>.Fail("bad_request", "Duration must be between 1h and 12h.");
        var now = DateTime.UtcNow;
        if (req.StartsAt < now)
            return Result<TableReservationDto>.Fail("bad_request", "StartsAt must be in the future.");

        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = scope.ServiceProvider.GetRequiredService<IBookingHubNotifier>();

        var table = await db.RestaurantTables.AsNoTracking()
            .Where(t => t.Number == tableNumber)
            .Select(t => new { t.RestaurantTableId, t.Number, t.Capacity })
            .FirstOrDefaultAsync(ct);
        if (table is null)
            return Result<TableReservationDto>.Fail("not_found", $"Table '{tableNumber}' not found.");

        if (req.GuestCount is { } gc && gc > table.Capacity)
            return Result<TableReservationDto>.Fail("bad_request", $"GuestCount {gc} exceeds table capacity {table.Capacity}.");

        // Идемпотентность: повтор OperationId => вернуть уже созданную бронь, без побочных эффектов.
        var existingId = await db.TableReservations.AsNoTracking()
            .Where(r => r.OperationId == req.OperationId)
            .Select(r => (Guid?)r.TableReservationId)
            .FirstOrDefaultAsync(ct);
        if (existingId is { } eid)
            return Result<TableReservationDto>.Ok(await LoadReservationDtoAsync(db, eid, ct));

        var startsAt = req.StartsAt;
        var endsAt = startsAt.AddMinutes(req.DurationMinutes);

        // Пересечение окон: Confirmed/Seated бронь с [startsAt, endsAt) -> конфликт.
        var conflict = await db.TableReservations.AsNoTracking()
            .Where(r => r.RestaurantTableId == table.RestaurantTableId
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.StartsAt < endsAt && startsAt < r.EndsAt)
            .OrderBy(r => r.StartsAt)
            .Select(r => new { r.TableReservationId, r.StartsAt, r.EndsAt })
            .FirstOrDefaultAsync(ct);
        if (conflict is not null)
            return Result<TableReservationDto>.Fail("conflict",
                $"Table is already reserved for this time window (conflicts with reservation {conflict.TableReservationId}).");

        var reservation = new TableReservation
        {
            TableReservationId = Guid.CreateVersion7(),
            RestaurantTableId = table.RestaurantTableId,
            StartsAt = startsAt,
            EndsAt = endsAt,
            DurationMinutes = req.DurationMinutes,
            Status = ReservationStatus.Confirmed,
            GuestName = req.GuestName,
            GuestCount = req.GuestCount,
            Phone = req.Phone,
            Notes = req.Notes,
            OperationId = req.OperationId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.TableReservations.Add(reservation);
        await db.SaveChangesAsync(ct);

        var dto = await LoadReservationDtoAsync(db, reservation.TableReservationId, ct);

        // Локальная доска (BookingHub) + облако (декоратор: outbox + WS TableStatusChanged).
        var overview = await BuildTableOverviewAsync(db, table.RestaurantTableId, table.Number, table.Capacity, now, ct);
        await notifier.NotifyTableStatusChangedAsync(table.Number, overview, now, ct);

        // Статус брони «создана» (old=null) — тот же контракт, что и из контроллера
        // (Reserve); диспетчер больше не пушит это сам — один путь для HTTP и WS.
        await notifier.NotifyReservationStatusChangedAsync(
            reservation.TableReservationId, table.Number,
            oldStatus: null, newStatus: ReservationStatus.Confirmed,
            reason: null, atUtc: now, ct);

        return Result<TableReservationDto>.Ok(dto);
    }

    /// <summary>Отмена брони с сайта. Идемпотентна: повтор => текущая (уже отменённая) бронь.</summary>
    public async Task<Result<TableReservationDto>> CancelReservationForGatewayAsync(
        Guid reservationId, string? reason, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = scope.ServiceProvider.GetRequiredService<IBookingHubNotifier>();

        var r = await db.TableReservations.FirstOrDefaultAsync(x => x.TableReservationId == reservationId, ct);
        if (r is null)
            return Result<TableReservationDto>.Fail("not_found", "Reservation not found.");
        if (r.Status is ReservationStatus.NoShow)
            return Result<TableReservationDto>.Fail("conflict", "Cannot cancel a no-show reservation.");
        if (r.Status is ReservationStatus.Cancelled)
        {
            // Ретрай шлюза после успешной отмены — отвечаем успехом с текущим состоянием.
            return Result<TableReservationDto>.Ok(await LoadReservationDtoAsync(db, reservationId, ct));
        }

        var oldStatus = r.Status;   // для пуша статуса брони (booking-service)
        var now = DateTime.UtcNow;
        r.Status = ReservationStatus.Cancelled;
        r.EndedAt = now;
        r.CancelReason = reason;
        r.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        var dto = await LoadReservationDtoAsync(db, reservationId, ct);
        var table = await db.RestaurantTables.AsNoTracking()
            .Where(t => t.RestaurantTableId == r.RestaurantTableId)
            .Select(t => new { t.Number, t.Capacity })
            .FirstAsync(ct);
        var overview = await BuildTableOverviewAsync(db, r.RestaurantTableId, table.Number, table.Capacity, now, ct);
        await notifier.NotifyTableStatusChangedAsync(table.Number, overview, now, ct);

        // Статус брони «отменена» с причиной — тот же контракт, что из контроллера (Cancel).
        await notifier.NotifyReservationStatusChangedAsync(
            reservationId, table.Number,
            oldStatus, ReservationStatus.Cancelled, reason, now, ct);

        return Result<TableReservationDto>.Ok(dto);
    }

    // События заказов от шлюза (OrderEvent: онлайн-оплата/отмена)

    /// <summary>
    /// Онлайн-оплата: факт оплаты фиксируется (идемпотентно, inbox-строкой), но заказ
    /// закрывается (Paid + ClosedAt) ТОЛЬКО из Served — по матрице контроллера. Оплата
    /// в процессе готовки НЕ снимает заказ с конвейера: дисплей кухни показывает только
    /// Accepted/Cooking/Ready, терминальный Paid сделал бы заказ невидимым для кухни
    /// и необратимым (из Paid переходов нет) — гость оплатил заранее, но блюдо ещё
    /// готовится. Событие о закрытии (served -> paid) уйдёт в облако в конце обслуживания.
    /// Поиск заказа — трёхуровневый:
    /// 1) по облачному order_id (рабочий путь: шлюз положил заказ через PlaceOnlineOrder);
    /// 2) по operation_id из payload (облако добавляет его в _add_paid_outbox — одна строка
    ///    на их стороне; локально готовы уже сейчас);
    /// 3) заказа нет вовсе (облако пока не вызывает place_online_order — отчёт, п.1):
    ///    создаём ЖИВОЙ заказ (Accepted) из payload (items/table_number/covers) — кухню он
    ///    виден, конвейер работает; оплата уже зафиксирована в облаке. Идемпотентно по
    ///    OperationId = operation_id || облачный order_id: ретрай события найдёт созданный
    ///    заказ по fallback-поиску и не задублирует.
    /// </summary>
    public async Task<Result<OrderDto>> ApplyOrderPaidAsync(
        Guid orderId, OnlineOrderEventPayload? payload, long dedupeId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var notifier = scope.ServiceProvider.GetRequiredService<IOrderHubNotifier>();

        if (await IsDuplicateAsync(db, InboxKinds.OrderEvent, dedupeId, ct))
            return Result<OrderDto>.Fail("duplicate", "Event already applied");

        var order = await db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderId == orderId, ct);

        // Fallback-поиск по operation_id (payload.operation_id либо облачный order_id).
        var operationLookup = payload?.OperationId ?? orderId;
        if (order is null)
            order = await db.Orders.Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.OperationId == operationLookup, ct);

        // Заказа нет — создаём ЖИВОЙ онлайн-заказ из payload (см. резюме выше).
        if (order is null && payload is { Items.Count: > 0 })
        {
            var created = await CreateOnlineOrderFromPayloadAsync(
                db, notifier, orderId, payload, dedupeId, ct);
            if (created is not null)
                return Result<OrderDto>.Ok(created);

            await MarkIncomingAsync(db, InboxKinds.OrderEvent, dedupeId, IncomingStatus.Rejected,
                "order not found and payload items are not resolvable", ct);
            return Result<OrderDto>.Fail("not_found", "Order not found");
        }

        if (order is null)
        {
            await MarkIncomingAsync(db, InboxKinds.OrderEvent, dedupeId, IncomingStatus.Rejected, "order not found", ct);
            return Result<OrderDto>.Fail("not_found", "Order not found");
        }
        if (order.Status == OrderStatus.Paid)
        {
            await MarkIncomingAsync(db, InboxKinds.OrderEvent, dedupeId, IncomingStatus.Duplicate, "already paid", ct);
            return Result<OrderDto>.Fail("duplicate", "Order already paid");
        }
        if (order.Status == OrderStatus.Cancelled)
        {
            await MarkIncomingAsync(db, InboxKinds.OrderEvent, dedupeId, IncomingStatus.Rejected, "order cancelled", ct);
            return Result<OrderDto>.Fail("conflict", "Cannot pay a cancelled order");
        }

        // Заказ ещё ОБСЛУЖИВАЕТСЯ (New/Accepted/Cooking/Ready): фиксируем оплату, конвейер
        // не трогаем — кухня продолжает готовить, дисплей продолжает показывать. Закрытие
        // случится в конце обслуживания (Served -> Paid).
        if (order.Status != OrderStatus.Served)
        {
            var now = DateTime.UtcNow;
            // Inbox-строка пишется ТЕМ ЖЕ SaveChanges — применение и фиксация идемпотентности
            // атомарны: ретрай события получит duplicate, а не повторную попытку закрытия.
            db.IncomingUpdates.Add(new IncomingUpdate
            {
                UpdateId = dedupeId,
                Kind = InboxKinds.OrderEvent,
                ReceivedAt = now,
                AppliedAt = now,
                Status = IncomingStatus.Applied,
                LastError = null
            });
            await db.SaveChangesAsync(ct);
            _log.LogInformation(
                "order_paid: order {Id} stays live ({Status}); payment is recorded in the cloud, kitchen keeps cooking",
                order.OrderId, order.Status);
            return Result<OrderDto>.Ok((await LoadFullAsync(db, order.OrderId, ct))!);
        }

        // Обслуживание завершено: закрываем как оплаченный (штатный Served -> Paid).
        var oldStatus = order.Status;
        var closedAt = DateTime.UtcNow;
        order.Status = OrderStatus.Paid;
        order.ClosedAt = closedAt;
        db.IncomingUpdates.Add(new IncomingUpdate
        {
            UpdateId = dedupeId,
            Kind = InboxKinds.OrderEvent,
            ReceivedAt = closedAt,
            AppliedAt = closedAt,
            Status = IncomingStatus.Applied,
            LastError = null
        });
        await db.SaveChangesAsync(ct);

        var dto = await LoadFullAsync(db, order.OrderId, ct);
        await notifier.NotifyOrderStatusChangedAsync(order.OrderId, oldStatus, OrderStatus.Paid, closedAt, ct);
        return Result<OrderDto>.Ok(dto!);
    }

    /// <summary>
    /// Восстановительный путь order_paid: создать ЖИВОЙ (Accepted) онлайн-заказ из payload.
    /// Создавать его сразу Paid нельзя: Paid терминален — дисплей кухни показывает только
    /// Accepted/Cooking/Ready, и заказ, «рождённый оплаченным», кухня бы не увидела и не
    /// смогла готовить (из Paid переходов нет). Оплата уже зафиксирована в облаке — точке
    /// нужен только рабочий конвейер; закроется заказ штатно в конце (Served -> Paid).
    /// Позиции с несуществующими блюдами пропускаются с warning (гость оплатил всё —
    /// отказ целиком лишил бы кухню остальных позиций); пустым результат = null.
    /// Идемпотентность: inbox-строка (dedupeId) пишется тем же SaveChanges, что и заказ.
    /// </summary>
    private async Task<OrderDto?> CreateOnlineOrderFromPayloadAsync(
        AppDbContext db, IOrderHubNotifier notifier,
        Guid cloudOrderId, OnlineOrderEventPayload payload, long dedupeId, CancellationToken ct)
    {
        var itemIds = payload.Items.Select(i => i.MenuItemId).Distinct().ToList();
        var dishes = await ResolveDishesAsync(db, itemIds, ct);
        var skipped = itemIds.Except(dishes.Keys).ToList();
        if (skipped.Count > 0)
            _log.LogWarning("order_paid fallback: menu items not found locally, skipped: {Ids}",
                string.Join(", ", skipped));
        if (dishes.Count == 0)
            return null;

        Guid? tableId = null;
        if (!string.IsNullOrWhiteSpace(payload.TableNumber))
        {
            tableId = await db.RestaurantTables.AsNoTracking()
                .Where(t => t.Number == payload.TableNumber)
                .Select(t => (Guid?)t.RestaurantTableId)
                .FirstOrDefaultAsync(ct);
        }

        var now = DateTime.UtcNow;
        var order = new Order
        {
            OrderId = Guid.CreateVersion7(),
            Number = (await db.Orders.AsNoTracking().MaxAsync(o => (int?)o.Number, ct) ?? 0) + 1,
            TableId = tableId,
            Covers = payload.Covers,
            Source = OrderSource.Online,
            // Живой заказ: кухне виден (KDS: Accepted/Cooking/Ready), конвейер работает.
            // Оплата зафиксирована в облаке (событие и значит «гость заплатил»); локально
            // заказ закроется в конце обслуживания штатным Served -> Paid.
            Status = OrderStatus.Accepted,
            CreatedBy = null,
            TotalAmount = 0m,
            // Ретрай события найдёт этот заказ по OperationId (fallback-поиск в ApplyOrderPaidAsync).
            OperationId = payload.OperationId ?? cloudOrderId,
            CreatedAt = now,
            Items = new()
        };

        foreach (var ri in payload.Items.Where(i => dishes.ContainsKey(i.MenuItemId)))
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
        db.IncomingUpdates.Add(new IncomingUpdate
        {
            UpdateId = dedupeId,
            Kind = InboxKinds.OrderEvent,
            ReceivedAt = now,
            AppliedAt = now,
            Status = IncomingStatus.Applied,
            LastError = null
        });
        await db.SaveChangesAsync(ct);

        var dto = await LoadFullAsync(db, order.OrderId, ct);
        // Кухня узнаёт о заказе (Created, статус accepted — сразу в очередь готовки).
        // Отдельного status_changed не шлём: заказ рождается accepted (это и есть его
        // начальное состояние), а оплата — облачный факт, не смена кухонного статуса.
        await notifier.NotifyOrderCreatedAsync(order.OrderId, dto!, now);
        return dto;
    }

    /// <summary>
    /// Отмена онлайн-заказа гостем: переиспользует OrderController.CancelOrder (та же логика
    /// отмены позиций/пересчёта/нотификации), но с pre-check статуса, чтобы ретрай события
    /// шлюза возвращал duplicate, а не конфликт. Поиск: order_id, затем OperationId
    /// (payload.operation_id || облачный order_id — закрывает и отмену заказа, созданного
    /// восстановительным путём из order_paid).
    /// </summary>
    public async Task<Result<OrderDto>> CancelOrderForGatewayAsync(
        Guid orderId, Guid? operationIdHint, string? reason, long dedupeId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (await IsDuplicateAsync(db, InboxKinds.OrderEvent, dedupeId, ct))
            return Result<OrderDto>.Fail("duplicate", "Event already applied");

        var orderIdToUse = orderId;
        var exists = await db.Orders.AsNoTracking().AnyAsync(o => o.OrderId == orderId, ct);
        if (!exists)
        {
            var operationLookup = operationIdHint ?? orderId;
            var fallbackId = await db.Orders.AsNoTracking()
                .Where(o => o.OperationId == operationLookup)
                .Select(o => (Guid?)o.OrderId)
                .FirstOrDefaultAsync(ct);
            if (fallbackId is { } fid)
                orderIdToUse = fid;
        }

        var status = await db.Orders.AsNoTracking()
            .Where(o => o.OrderId == orderIdToUse)
            .Select(o => (OrderStatus?)o.Status)
            .FirstOrDefaultAsync(ct);
        if (status is null)
        {
            await MarkIncomingAsync(db, InboxKinds.OrderEvent, dedupeId, IncomingStatus.Rejected, "order not found", ct);
            return Result<OrderDto>.Fail("not_found", "Order not found");
        }
        if (status == OrderStatus.Cancelled)
        {
            // Дубль не плодит вторую inbox-строку: применённая строка уже фиксирует ключ.
            return Result<OrderDto>.Fail("duplicate", "Order already cancelled");
        }
        if (status == OrderStatus.Paid)
        {
            await MarkIncomingAsync(db, InboxKinds.OrderEvent, dedupeId, IncomingStatus.Rejected, "order paid", ct);
            return Result<OrderDto>.Fail("conflict", "Cannot cancel a paid order");
        }

        // Тот же scoped AppDbContext: inbox-строка уедет одним SaveChanges с отменой.
        db.IncomingUpdates.Add(new IncomingUpdate
        {
            UpdateId = dedupeId,
            Kind = InboxKinds.OrderEvent,
            ReceivedAt = DateTime.UtcNow,
            AppliedAt = DateTime.UtcNow,
            Status = IncomingStatus.Applied,
            LastError = null
        });

        var c = scope.ServiceProvider.GetRequiredService<OrderController>();
        var ar = await c.CancelOrder(orderIdToUse, new CancelRequest(reason), ct);
        var u = Unwrap(ar);
        return new Result<OrderDto>(u.Value, u.ErrorCode, u.Message);
    }

    // Мастер-данные от шлюза (MasterdataBatch: стоп-лист/цена/доступность)

    /// <summary>
    /// Стоп-лист из облака. add=true — зеркалит StopListController.Add (upsert причины),
    /// add=false — Remove (идемпотентно: нет строки => всё равно applied).
    /// </summary>
    public async Task<OpResult> ApplyStopListUpdateAsync(
        Guid menuItemId, string? reason, bool add, long updateId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (await IsDuplicateAsync(db, InboxKinds.Masterdata, updateId, ct))
            return OpResult.Fail("duplicate", "Update already applied");

        if (add)
        {
            var dishExists = await db.Dishes.AsNoTracking().AnyAsync(d => d.DishId == menuItemId, ct);
            if (!dishExists)
            {
                await MarkIncomingAsync(db, InboxKinds.Masterdata, updateId, IncomingStatus.Rejected, "dish not found", ct);
                return OpResult.Fail("not_found", $"Dish {menuItemId} not found.");
            }
            var existing = await db.StopList.FirstOrDefaultAsync(s => s.MenuItemId == menuItemId, ct);
            if (existing is null)
                db.StopList.Add(new StopList
                {
                    MenuItemId = menuItemId,
                    Reason = reason,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = Guid.Empty, // облачное обновление — как ResolveUser() без заголовка
                });
            else if (reason is not null)
                existing.Reason = reason;
        }
        else
        {
            var row = await db.StopList.FirstOrDefaultAsync(s => s.MenuItemId == menuItemId, ct);
            if (row is not null) db.StopList.Remove(row);
        }

        db.IncomingUpdates.Add(new IncomingUpdate
        {
            UpdateId = updateId,
            Kind = InboxKinds.Masterdata,
            ReceivedAt = DateTime.UtcNow,
            AppliedAt = DateTime.UtcNow,
            Status = IncomingStatus.Applied,
            LastError = null
        });
        await db.SaveChangesAsync(ct);
        return OpResult.Ok();
    }

    /// <summary>Локальная цена блюда из облака (MenuOverride.LocalPrice; null = вернуться к BasePrice).</summary>
    public async Task<OpResult> ApplyPriceOverrideAsync(
        Guid dishId, decimal? localPrice, long updateId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (await IsDuplicateAsync(db, InboxKinds.Masterdata, updateId, ct))
            return OpResult.Fail("duplicate", "Update already applied");

        var dishExists = await db.Dishes.AsNoTracking().AnyAsync(d => d.DishId == dishId, ct);
        if (!dishExists)
        {
            await MarkIncomingAsync(db, InboxKinds.Masterdata, updateId, IncomingStatus.Rejected, "dish not found", ct);
            return OpResult.Fail("not_found", $"Dish {dishId} not found.");
        }

        var ov = await db.MenuOverrides.FirstOrDefaultAsync(o => o.DishId == dishId, ct);
        if (ov is null)
        {
            if (localPrice is not null)
                db.MenuOverrides.Add(new MenuOverride
                {
                    DishId = dishId,
                    LocalPrice = localPrice,
                    IsAvailable = true,
                    Version = 1,
                    UpdatedAt = DateTime.UtcNow
                });
        }
        else
        {
            ov.LocalPrice = localPrice;
            ov.Version++;
            ov.UpdatedAt = DateTime.UtcNow;
        }

        db.IncomingUpdates.Add(new IncomingUpdate
        {
            UpdateId = updateId,
            Kind = InboxKinds.Masterdata,
            ReceivedAt = DateTime.UtcNow,
            AppliedAt = DateTime.UtcNow,
            Status = IncomingStatus.Applied,
            LastError = null
        });
        await db.SaveChangesAsync(ct);
        return OpResult.Ok();
    }

    /// <summary>Доступность блюда из облака (MenuOverride.IsAvailable).</summary>
    public async Task<OpResult> ApplyAvailabilityOverrideAsync(
        Guid dishId, bool isAvailable, long updateId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (await IsDuplicateAsync(db, InboxKinds.Masterdata, updateId, ct))
            return OpResult.Fail("duplicate", "Update already applied");

        var dishExists = await db.Dishes.AsNoTracking().AnyAsync(d => d.DishId == dishId, ct);
        if (!dishExists)
        {
            await MarkIncomingAsync(db, InboxKinds.Masterdata, updateId, IncomingStatus.Rejected, "dish not found", ct);
            return OpResult.Fail("not_found", $"Dish {dishId} not found.");
        }

        var ov = await db.MenuOverrides.FirstOrDefaultAsync(o => o.DishId == dishId, ct);
        if (ov is null)
            db.MenuOverrides.Add(new MenuOverride
            {
                DishId = dishId,
                LocalPrice = null,
                IsAvailable = isAvailable,
                Version = 1,
                UpdatedAt = DateTime.UtcNow
            });
        else
        {
            ov.IsAvailable = isAvailable;
            ov.Version++;
            ov.UpdatedAt = DateTime.UtcNow;
        }

        db.IncomingUpdates.Add(new IncomingUpdate
        {
            UpdateId = updateId,
            Kind = InboxKinds.Masterdata,
            ReceivedAt = DateTime.UtcNow,
            AppliedAt = DateTime.UtcNow,
            Status = IncomingStatus.Applied,
            LastError = null
        });
        await db.SaveChangesAsync(ct);
        return OpResult.Ok();
    }

    // Inbox (идемпотентность входящих)

    /// <summary>FNV-1a 64 — стабильный dedupe-ключ из строкового event_id шлюза.</summary>
    public static long StableDedupeId(string s)
    {
        unchecked
        {
            ulong h = 14695981039346656037UL;
            foreach (var b in System.Text.Encoding.UTF8.GetBytes(s))
            {
                h ^= b;
                h *= 1099511628211UL;
            }
            return (long)h;
        }
    }

    private static async Task<bool> IsDuplicateAsync(AppDbContext db, string kind, long updateId, CancellationToken ct)
        => await db.IncomingUpdates.AsNoTracking()
            .AnyAsync(x => x.Kind == kind && x.UpdateId == updateId, ct);

    private static async Task MarkIncomingAsync(
        AppDbContext db, string kind, long updateId, string status, string? error, CancellationToken ct)
    {
        db.IncomingUpdates.Add(new IncomingUpdate
        {
            UpdateId = updateId,
            Kind = kind,
            ReceivedAt = DateTime.UtcNow,
            AppliedAt = DateTime.UtcNow,
            Status = status,
            LastError = error
        });
        await db.SaveChangesAsync(ct);
    }

    // Outbox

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

    // хелперы (для CreateOnlineOrder)

    // helpers (для CreateOnlineOrder и booking-WS-пути)

    /// <summary>Бронь по id — простая проекция (зеркало LoadReservationAsync контроллера).</summary>
    private static async Task<TableReservationDto?> LoadReservationDtoAsync(
        AppDbContext db, Guid reservationId, CancellationToken ct)
        => await db.TableReservations.AsNoTracking()
            .Where(r => r.TableReservationId == reservationId)
            .Select(r => new TableReservationDto(
                r.TableReservationId, r.RestaurantTableId,
                r.Table!.Number, r.Table!.Capacity,
                r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
                r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
                r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason))
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// Обзор стола ДВУМЯ простыми запросами (стол + активная бронь) — вместо коррелированного
    /// подзапроса BuildOverviewAsync контроллера (EF транслирует его в APPLY). Та же семантика:
    /// активна Confirmed/Seated бронь с StartsAt &lt;= moment &lt; EndsAt.
    /// </summary>
    private static async Task<TableOverviewDto> BuildTableOverviewAsync(
        AppDbContext db, Guid restaurantTableId, string number, int capacity, DateTime moment, CancellationToken ct)
    {
        var active = await db.TableReservations.AsNoTracking()
            .Where(r => r.RestaurantTableId == restaurantTableId
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.StartsAt <= moment && moment < r.EndsAt)
            .OrderBy(r => r.StartsAt)
            .Select(r => new TableReservationDto(
                r.TableReservationId, r.RestaurantTableId,
                number, capacity,
                r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
                r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
                r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason))
            .FirstOrDefaultAsync(ct);

        var occupancy = active?.Status switch
        {
            ReservationStatus.Seated => TableOccupancy.Seated,
            ReservationStatus.Confirmed => TableOccupancy.Reserved,
            _ => TableOccupancy.Free,
        };
        return new TableOverviewDto(number, capacity, occupancy, active);
    }

    private static async Task<OrderDto?> LoadFullAsync(AppDbContext db, Guid orderId, CancellationToken ct) => await db.Orders.AsNoTracking()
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

    // ActionResult unwrap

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
    public static Result<T> Fail(string code, string message) => new(default, code, message);
}

/// <summary>Результат операции без значения (masterdata-применения и т.п.).</summary>
public sealed record OpResult(string? ErrorCode, string? Message)
{
    public bool Success => ErrorCode is null;
    public static OpResult Ok() => new(null, null);
    public static OpResult Fail(string code, string message) => new(code, message);
}

/// <summary>Ключи идемпотентности входящих событий/обновлений (IncomingUpdates.Kind).</summary>
public static class InboxKinds
{
    public const string OrderEvent = "order_event";
    public const string Masterdata = "masterdata";
}

/// <summary>
/// Payload события order.paid из order-service (_add_paid_outbox): {order_id, created_at,
/// total, payment_status, table_number, covers, items: [{dish_id, quantity, unit_price,
/// course, seat, notes, modifiers}]}. operation_id сейчас облако НЕ кладёт (см. отчёт
/// несовпадений, п.2) — поле опционально: когда облако добавит его, локальный
/// fallback-поиск заработает без изменений здесь.
/// </summary>
public sealed record OnlineOrderEventPayload(
    Guid? OperationId,
    string? TableNumber,
    short? Covers,
    IReadOnlyList<OnlineOrderItemSpec> Items);

/// <summary>Позиция заказа из payload события (dish_id+quantity у облака; локально —
/// menu_item_id+qty, как в CreateOrderItemRequest).</summary>
public sealed record OnlineOrderItemSpec(
    Guid MenuItemId,
    int Qty,
    short? Course,
    short? Seat,
    string? Notes);


/// <summary>Статусы строк inbox (IncomingUpdates.Status).</summary>
public static class IncomingStatus
{
    public const string Applied = "applied";
    public const string Duplicate = "duplicate";
    public const string Rejected = "rejected";
}
