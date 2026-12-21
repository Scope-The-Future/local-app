using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Server.Hubs;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("api")]
public sealed class BookingController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IBookingHubNotifier _notifier;

    private const int MinReservationHours = 1;
    private const int MaxReservationHours = 12;

    private const int MinCapacity = 1;
    private const int MaxCapacity = 64;

    public BookingController(AppDbContext db, IBookingHubNotifier notifier)
    {
        _db = db;
        _notifier = notifier;
    }

    // GET /api/tables?at=... — обзор занятости всех столов
    [HttpGet("tables")]
    public async Task<ActionResult<IReadOnlyList<TableOverviewDto>>> ListTables(
        [FromQuery] DateTime? at, CancellationToken ct)
    {
        var moment = at ?? DateTime.UtcNow;
        var rows = await LoadOverviewRowsAsync(moment, ct);
        return Ok(rows);
    }

    // GET /api/tables/{tableNumber}/state?at=... — состояние стола в момент
    [HttpGet("tables/{tableNumber}/state")]
    public async Task<ActionResult<TableStateDto>> GetTableState(
        string tableNumber, [FromQuery] DateTime? at, CancellationToken ct)
    {
        var table = await ResolveTableAsync(tableNumber, ct);
        if (table is null) return NotFound($"Table '{tableNumber}' not found.");

        var moment = at ?? DateTime.UtcNow;

        // Активная бронь в момент: Confirmed/Seated с StartsAt <= moment < EndsAt.
        var activeId = await _db.TableReservations.AsNoTracking()
            .Where(r => r.RestaurantTableId == table.RestaurantTableId
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.StartsAt <= moment && moment < r.EndsAt)
            .OrderBy(r => r.StartsAt)
            .Select(r => (Guid?)r.TableReservationId)
            .FirstOrDefaultAsync(ct);

        TableReservationDto? activeDto = null;
        if (activeId is { } aid)
            activeDto = await LoadReservationAsync(aid, ct);

        // Следующая предстоящая Confirmed бронь (StartsAt > moment), ближайшая.
        var nextId = await _db.TableReservations.AsNoTracking()
            .Where(r => r.RestaurantTableId == table.RestaurantTableId
                && r.Status == ReservationStatus.Confirmed
                && r.StartsAt > moment)
            .OrderBy(r => r.StartsAt)
            .Select(r => (Guid?)r.TableReservationId)
            .FirstOrDefaultAsync(ct);

        TableReservationDto? nextDto = null;
        if (nextId is { } nid)
            nextDto = await LoadReservationAsync(nid, ct);

        var occupancy = activeDto?.Status switch
        {
            ReservationStatus.Seated => TableOccupancy.Seated,
            ReservationStatus.Confirmed => TableOccupancy.Reserved,
            _ => TableOccupancy.Free,
        };

        return Ok(new TableStateDto(tableNumber, table.Capacity, occupancy, activeDto, nextDto, moment));
    }

    // GET /api/tables/{tableNumber}/availability?from=...&to=... — свободен ли стол на окно
    [HttpGet("tables/{tableNumber}/availability")]
    public async Task<ActionResult<AvailabilityResultDto>> CheckAvailability(
        string tableNumber, [FromQuery] DateTime from, [FromQuery] DateTime to, CancellationToken ct)
    {
        if (to <= from) return BadRequest("to must be greater than from.");
        var table = await ResolveTableAsync(tableNumber, ct);
        if (table is null) return NotFound($"Table '{tableNumber}' not found.");

        var conflict = await FindOverlapAsync(table.RestaurantTableId, from, to, ct);
        return Ok(new AvailabilityResultDto(tableNumber, from, to, conflict is null,
            conflict is null ? null : ToDto(conflict)));
    }

    // GET /api/tables/{tableNumber}/reservations?from=...&to=... — список броней стола
    [HttpGet("tables/{tableNumber}/reservations")]
    public async Task<ActionResult<IReadOnlyList<TableReservationDto>>> ListReservations(
        string tableNumber, [FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
    {
        var table = await ResolveTableAsync(tableNumber, ct);
        if (table is null) return NotFound($"Table '{tableNumber}' not found.");

        var list = await _db.TableReservations.AsNoTracking()
            .Where(r => r.RestaurantTableId == table.RestaurantTableId)
            .Where(r => from == null || r.EndsAt > from)
            .Where(r => to == null || r.StartsAt < to)
            .OrderBy(r => r.StartsAt)
            .Select(r => new TableReservationDto(
                r.TableReservationId, r.RestaurantTableId, r.Table!.Number, r.Table!.Capacity,
                r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
                r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
                r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason))
            .ToListAsync(ct);
        return Ok(list);
    }

    // POST /api/tables/{tableNumber}/reservations — забронировать
    // DurationMinutes ограничен [MinReservationHours, MaxReservationHours] часами.
    // OperationId — идемпотентность: повтор того же ключа => вернуть уже созданную бронь (200).
    [HttpPost("tables/{tableNumber}/reservations")]
    public async Task<ActionResult<TableReservationDto>> Reserve(
        string tableNumber, [FromBody] CreateReservationRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId is required.");
        if (req.DurationMinutes <= 0)
            return BadRequest("DurationMinutes must be > 0.");

        var minMin = MinReservationHours * 60;
        var maxMin = MaxReservationHours * 60;
        if (req.DurationMinutes < minMin || req.DurationMinutes > maxMin)
            return BadRequest(
                $"Duration must be between {MinReservationHours}h and {MaxReservationHours}h.");

        var now = DateTime.UtcNow;
        if (req.StartsAt < now)
            return BadRequest("StartsAt must be in the future.");

        var table = await ResolveTableAsync(tableNumber, ct);
        if (table is null) return NotFound($"Table '{tableNumber}' not found.");

        if (req.GuestCount is { } gc && gc > table.Capacity)
            return BadRequest($"GuestCount {gc} exceeds table capacity {table.Capacity}.");

        // Идемпотентность: повтор OperationId => вернуть уже созданную бронь (200), без побочных эффектов.
        var existingId = await _db.TableReservations.AsNoTracking()
            .Where(r => r.OperationId == req.OperationId)
            .Select(r => r.TableReservationId)
            .FirstOrDefaultAsync(ct);
        if (existingId != Guid.Empty)
            return Ok(await LoadReservationAsync(existingId, ct));

        var startsAt = req.StartsAt;
        var endsAt = startsAt.AddMinutes(req.DurationMinutes);

        using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Пересечение окон: Confirmed/Seated бронь с [startsAt, endsAt) -> конфликт.
        var conflict = await FindOverlapAsync(table.RestaurantTableId, startsAt, endsAt, ct);
        if (conflict is not null)
            return Conflict(new
            {
                message = "Table is already reserved for this time window.",
                conflict = ToDto(conflict),
            });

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
        _db.TableReservations.Add(reservation);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = await LoadReservationAsync(reservation.TableReservationId, ct);

        // Пуш: стол перешёл Free → Reserved (или остался в прежней занятости, если бронь в будущем —
        // но доске всё равно полезно пересчитать NextReservation; шлём единое событие состояния).
        await NotifyTableStatusChangedAsync(tableNumber, now, ct);

        // Пуш: статус брони «создана» (old=null) — сайт/booking узнают о бронировании сразу.
        await _notifier.NotifyReservationStatusChangedAsync(
            reservation.TableReservationId, tableNumber,
            oldStatus: null, newStatus: ReservationStatus.Confirmed,
            reason: null, atUtc: now, ct);

        return CreatedAtAction(nameof(GetReservation), new { TableReservationId = reservation.TableReservationId }, dto);
    }

    // GET /api/reservations/{TableReservationId} — одна бронь (цель CreatedAtAction из Reserve)
    [HttpGet("reservations/{TableReservationId}")]
    public async Task<ActionResult<TableReservationDto>> GetReservation(Guid TableReservationId, CancellationToken ct)
    {
        var dto = await LoadReservationAsync(TableReservationId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // POST /api/reservations/{TableReservationId}/cancel — отмена (Confirmed → Cancelled)
    [HttpPost("reservations/{TableReservationId}/cancel")]
    public async Task<ActionResult<TableReservationDto>> Cancel(
        Guid TableReservationId, [FromBody] CancelReservationRequest req, CancellationToken ct)
    {
        var r = await _db.TableReservations.FirstOrDefaultAsync(x => x.TableReservationId == TableReservationId, ct);
        if (r is null) return NotFound("Reservation not found.");
        if (r.Status is ReservationStatus.Cancelled) return Conflict("Reservation already cancelled.");
        if (r.Status is ReservationStatus.Seated) return Conflict("Cannot cancel a seated reservation.");
        if (r.Status is ReservationStatus.Completed) return Conflict("Cannot cancel a completed reservation.");
        if (r.Status is ReservationStatus.NoShow) return Conflict("Cannot cancel a no-show reservation.");

        var oldStatus = r.Status;   // для пуша статуса брони (до мутации!)
        var now = DateTime.UtcNow;
        r.Status = ReservationStatus.Cancelled;
        r.EndedAt = now;
        r.CancelReason = req.Reason;
        r.UpdatedAt = now;

        await _db.SaveChangesAsync(ct);

        var tableNumber = await TableNumberOfAsync(r.RestaurantTableId, ct);
        await NotifyTableStatusChangedAsync(tableNumber, now, ct);
        await _notifier.NotifyReservationStatusChangedAsync(
            TableReservationId, tableNumber,
            oldStatus, ReservationStatus.Cancelled, req.Reason, now, ct);

        return Ok(await LoadReservationAsync(TableReservationId, ct));
    }

    // POST /api/reservations/{TableReservationId}/status — жизненный цикл
    // Confirmed → Seated, Seated → Completed, Confirmed → NoShow. Cancelled — через /cancel.
    [HttpPost("reservations/{TableReservationId}/status")]
    public async Task<ActionResult<TableReservationDto>> SetStatus(
        Guid TableReservationId, [FromBody] SetReservationStatusRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId must not be empty when provided.");

        var r = await _db.TableReservations.FirstOrDefaultAsync(x => x.TableReservationId == TableReservationId, ct);
        if (r is null) return NotFound("Reservation not found.");
        if (r.Status is ReservationStatus.Cancelled)
            return Conflict("Cancelled reservation status cannot be changed.");

        // Идемпотентность: уже в запрошенном статусе => вернуть текущее (200). Пуша нет (состояние не сменилось).
        if (r.Status == req.Status)
            return Ok(await LoadReservationAsync(TableReservationId, ct));

        var allowed = (r.Status, req.Status) switch
        {
            (ReservationStatus.Confirmed, ReservationStatus.Seated) => true,
            (ReservationStatus.Seated, ReservationStatus.Completed) => true,
            (ReservationStatus.Confirmed, ReservationStatus.NoShow) => true,
            _ => false,
        };
        if (!allowed)
            return Conflict($"Transition {r.Status} → {req.Status} is not allowed.");

        var oldStatus = r.Status;
        var now = DateTime.UtcNow;
        r.Status = req.Status;
        r.UpdatedAt = now;
        // Терминальные (Completed/NoShow) фиксируют момент окончания.
        if (req.Status is ReservationStatus.Completed or ReservationStatus.NoShow)
            r.EndedAt ??= now;

        await _db.SaveChangesAsync(ct);

        var tableNumber = await TableNumberOfAsync(r.RestaurantTableId, ct);
        await NotifyTableStatusChangedAsync(tableNumber, now, ct);
        await _notifier.NotifyReservationStatusChangedAsync(
            TableReservationId, tableNumber,
            oldStatus, req.Status, reason: null, atUtc: now, ct);

        return Ok(await LoadReservationAsync(TableReservationId, ct));
    }

    //==================================================================
    // Управление столами: создание / удаление / смена вместимости.
    // Структурные изменения доски — отдельные события хаба (TableCreated/Deleted/CapacityChanged).
    //==================================================================

    // POST /api/tables — создать стол (номер + вместимость)
    // Идемпотентность по Number (номер уникален): повтор создания того же номера => 200 + существующий
    // стол. OperationId — сквозной ключ операции (логи/аудит), на уровне стола не хранится.
    [HttpPost("tables")]
    public async Task<ActionResult<TableOverviewDto>> CreateTable(
        [FromBody] CreateTableRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId is required.");
        if (string.IsNullOrWhiteSpace(req.Number))
            return BadRequest("Number is required.");
        if (req.Capacity < MinCapacity || req.Capacity > MaxCapacity)
            return BadRequest($"Capacity must be between {MinCapacity} and {MaxCapacity}.");

        var number = req.Number.Trim();

        // Идемпотентность по Number: стол с таким номером уже есть => вернуть его (200).
        var existing = await _db.RestaurantTables.AsNoTracking()
            .Where(t => t.Number == number)
            .Select(t => new { t.RestaurantTableId, t.Number, t.Capacity })
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            var existingOverview = await BuildOverviewAsync(existing.RestaurantTableId, DateTime.UtcNow, ct);
            return Ok(existingOverview);
        }

        var table = new RestaurantTable
        {
            RestaurantTableId = Guid.CreateVersion7(),
            Number = number,
            Capacity = req.Capacity,
        };
        _db.RestaurantTables.Add(table);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Гонка: другой запрос успел вставить стол с тем же номером (unique-индекс на Number).
            return Conflict($"Table '{number}' already exists.");
        }

        var now = DateTime.UtcNow;
        var overview = await BuildOverviewAsync(table.RestaurantTableId, now, ct);

        // Пуш: новый стол появился на доске.
        await _notifier.NotifyTableCreatedAsync(number, overview, now, ct);

        return CreatedAtAction(nameof(GetTableState), new { tableNumber = number }, overview);
    }

    // DELETE /api/tables/{tableNumber} — удалить стол
    // Нельзя удалить стол с активными бронями (Confirmed/Seated в момент now) — 409.
    // Прошлые/отменённые брони не мешают (каскадно не трогаем; Restrict на FK в конфигурации
    // означает, что стол нельзя удалить, пока есть хоть одна бронь — поэтому на бою либо запрещаем
    // удаление с любыми бронями, либо меняем поведение. Здесь: блокируем только активные, а при
    // наличии исторических — возвращаем 409 со списком активных, предлагая завершить их сначала).
    [HttpDelete("tables/{tableNumber}")]
    public async Task<IActionResult> DeleteTable(string tableNumber, CancellationToken ct)
    {
        var table = await _db.RestaurantTables.FirstOrDefaultAsync(t => t.Number == tableNumber, ct);
        if (table is null) return NotFound($"Table '{tableNumber}' not found.");

        var now = DateTime.UtcNow;

        // Активные брони (Confirmed/Seated в момент now) — нельзя удалять занятый стол.
        var hasActive = await _db.TableReservations.AsNoTracking()
            .AnyAsync(r => r.RestaurantTableId == table.RestaurantTableId
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.StartsAt <= now && now < r.EndsAt, ct);
        if (hasActive)
            return Conflict("Cannot delete a table with an active reservation (finish or cancel it first).");

        // Будущие Confirmed брони — тоже блокируют (гость зарезервирован на будущее).
        var hasFuture = await _db.TableReservations.AsNoTracking()
            .AnyAsync(r => r.RestaurantTableId == table.RestaurantTableId
                && r.Status == ReservationStatus.Confirmed
                && r.StartsAt > now, ct);
        if (hasFuture)
            return Conflict("Cannot delete a table with future confirmed reservations (cancel them first).");

        try
        {
            _db.RestaurantTables.Remove(table);
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Restrict-FK: есть исторические брони. На бою решается soft-delete или каскадом;
            // здесь возвращаем 409 — стол со историей не удаляется физически.
            return Conflict("Table has reservation history and cannot be hard-deleted (use soft-delete in production).");
        }

        // Пуш: стол исчез с доски. Шлём только при успешном удалении.
        await _notifier.NotifyTableDeletedAsync(tableNumber, now, ct);

        return NoContent();
    }

    // PATCH /api/tables/{tableNumber}/capacity — изменить вместимость стола
    // Нельзя уменьшить вместимость ниже кол-ва гостей в активной брони (иначе бронь станет невалидной).
    [HttpPatch("tables/{tableNumber}/capacity")]
    public async Task<ActionResult<TableOverviewDto>> UpdateTableCapacity(
        string tableNumber, [FromBody] UpdateTableCapacityRequest req, CancellationToken ct)
    {
        if (req.Capacity < MinCapacity || req.Capacity > MaxCapacity)
            return BadRequest($"Capacity must be between {MinCapacity} and {MaxCapacity}.");

        var table = await _db.RestaurantTables.FirstOrDefaultAsync(t => t.Number == tableNumber, ct);
        if (table is null) return NotFound($"Table '{tableNumber}' not found.");

        // Активная бронь с GuestCount > новой вместимости — нельзя (бронь станет переполненной).
        var now = DateTime.UtcNow;
        var tooManyGuests = await _db.TableReservations.AsNoTracking()
            .Where(r => r.RestaurantTableId == table.RestaurantTableId
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.GuestCount != null && r.GuestCount > req.Capacity)
            .Select(r => r.GuestCount!.Value)
            .ToListAsync(ct);
        if (tooManyGuests.Count > 0)
            return Conflict(
                $"Cannot reduce capacity to {req.Capacity}: an active reservation has {tooManyGuests.Max()} guests.");

        table.Capacity = req.Capacity;
        await _db.SaveChangesAsync(ct);

        var overview = await BuildOverviewAsync(table.RestaurantTableId, now, ct);

        // Пуш: вместимость изменилась (занятость/активная бронь сохраняются).
        await _notifier.NotifyTableCapacityChangedAsync(tableNumber, overview, now, ct);

        return Ok(overview);
    }

    // хелперы

    private sealed record TableRef(Guid RestaurantTableId, int Capacity);

    private Task<TableRef?> ResolveTableAsync(string tableNumber, CancellationToken ct)
        => _db.RestaurantTables.AsNoTracking()
            .Where(t => t.Number == tableNumber)
            .Select(t => new TableRef(t.RestaurantTableId, t.Capacity))
            .FirstOrDefaultAsync(ct);

    /// <summary>Номер стола по RestaurantTableId (для пуша из Cancel/SetStatus, где есть только id брони).</summary>
    private async Task<string> TableNumberOfAsync(Guid restaurantTableId, CancellationToken ct)
        => await _db.RestaurantTables.AsNoTracking()
            .Where(t => t.RestaurantTableId == restaurantTableId)
            .Select(t => t.Number)
            .FirstAsync(ct);

    /// <summary>Первая Confirmed/Seated бронь стола, пересекающаяся с окном [from, to).
    /// Загружается с Table-навигацией (для ToDto в ответе о конфликте).</summary>
    private Task<TableReservation?> FindOverlapAsync(Guid tableId, DateTime from, DateTime to, CancellationToken ct)
        => _db.TableReservations.AsNoTracking()
            .Include(r => r.Table)
            .Where(r => r.RestaurantTableId == tableId
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.StartsAt < to && from < r.EndsAt)
            .OrderBy(r => r.StartsAt)
            .FirstOrDefaultAsync(ct);

    private Task<TableReservationDto?> LoadReservationAsync(Guid TableReservationId, CancellationToken ct)
        => _db.TableReservations.AsNoTracking()
            .Where(r => r.TableReservationId == TableReservationId)
            .Select(r => new TableReservationDto(
                r.TableReservationId, r.RestaurantTableId, r.Table!.Number, r.Table!.Capacity,
                r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
                r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
                r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason))
            .FirstOrDefaultAsync(ct);

    /// <summary>Маппинг загруженной сущности (с Table-навигацией) в DTO — для ответа о конфликте.</summary>
    private static TableReservationDto ToDto(TableReservation r) => new(
        r.TableReservationId, r.RestaurantTableId, r.Table?.Number, r.Table?.Capacity ?? 0,
        r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
        r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
        r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason);

    /// <summary>Полный обзор стола на момент (для пуша TableStatusChanged/Created/CapacityChanged).
    /// Повторяет логику ListTables, но для одного стола. ДВА простых запроса (стол + активная
    /// бронь) вместо коррелированного подзапроса: EF транслирует коррелированный FirstOrDefault
    /// в APPLY, который SQLite (тестовая среда) не поддерживает; плоские запросы одинаково
    /// работают на Npgsql и SQLite. Та же семантика: активна Confirmed/Seated бронь с
    /// StartsAt &lt;= moment &lt; EndsAt.</summary>
    private async Task<TableOverviewDto> BuildOverviewAsync(Guid restaurantTableId, DateTime moment, CancellationToken ct)
    {
        var table = await _db.RestaurantTables.AsNoTracking()
            .Where(t => t.RestaurantTableId == restaurantTableId)
            .Select(t => new { t.Number, t.Capacity })
            .FirstOrDefaultAsync(ct);
        if (table is null)
            return new TableOverviewDto("", 0, TableOccupancy.Free, null);

        var active = await _db.TableReservations.AsNoTracking()
            .Where(r => r.RestaurantTableId == restaurantTableId
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.StartsAt <= moment && moment < r.EndsAt)
            .OrderBy(r => r.StartsAt)
            .Select(r => new TableReservationDto(
                r.TableReservationId, r.RestaurantTableId, table.Number, table.Capacity,
                r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
                r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
                r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason))
            .FirstOrDefaultAsync(ct);

        return new TableOverviewDto(
            table.Number,
            table.Capacity,
            active?.Status switch
            {
                ReservationStatus.Seated => TableOccupancy.Seated,
                ReservationStatus.Confirmed => TableOccupancy.Reserved,
                _ => TableOccupancy.Free,
            },
            active);
    }

    /// <summary>Все столы + занятость в момент (для ListTables). Плоские запросы + склейка в
    /// памяти (аналогично BuildOverviewAsync): без APPLY, совместимо с SQLite.</summary>
    private async Task<List<TableOverviewDto>> LoadOverviewRowsAsync(DateTime moment, CancellationToken ct)
    {
        var tables = await _db.RestaurantTables.AsNoTracking()
            .OrderBy(t => t.Number)
            .Select(t => new { t.RestaurantTableId, t.Number, t.Capacity })
            .ToListAsync(ct);

        var actives = await _db.TableReservations.AsNoTracking()
            .Where(r => (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.StartsAt <= moment && moment < r.EndsAt)
            .OrderBy(r => r.StartsAt)
            .Select(r => new TableReservationDto(
                r.TableReservationId, r.RestaurantTableId, r.Table!.Number, r.Table!.Capacity,
                r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
                r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
                r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason))
            .ToListAsync(ct);

        // Первая (по StartsAt) активная бронь на каждый стол.
        var activeByTable = new Dictionary<Guid, TableReservationDto>();
        foreach (var r in actives)
            if (!activeByTable.ContainsKey(r.RestaurantTableId))
                activeByTable[r.RestaurantTableId] = r;

        return tables
            .Select(t => new TableOverviewDto(
                t.Number,
                t.Capacity,
                activeByTable.GetValueOrDefault(t.RestaurantTableId)?.Status switch
                {
                    ReservationStatus.Seated => TableOccupancy.Seated,
                    ReservationStatus.Confirmed => TableOccupancy.Reserved,
                    _ => TableOccupancy.Free,
                },
                activeByTable.GetValueOrDefault(t.RestaurantTableId)))
            .ToList();
    }

    /// <summary>Пуш «стол изменился» после действий с бронью (резерв/сажать/завершить/отмена/NoShow).
    /// Загружает свежий обзор стола и шлёт единое событие состояния.</summary>
    private async Task NotifyTableStatusChangedAsync(string tableNumber, DateTime atUtc, CancellationToken ct)
    {
        var overview = await BuildOverviewAsync(
            await _db.RestaurantTables.AsNoTracking()
                .Where(t => t.Number == tableNumber)
                .Select(t => t.RestaurantTableId).FirstAsync(ct),
            atUtc, ct);
        await _notifier.NotifyTableStatusChangedAsync(tableNumber, overview, atUtc, ct);
    }
}
