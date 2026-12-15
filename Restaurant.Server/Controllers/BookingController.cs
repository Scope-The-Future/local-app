using Microsoft.AspNetCore.Mvc;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("api")]
public sealed class BookingController : ControllerBase
{
    private readonly AppDbContext _db;

    // Мин/макс длительность брони в часах («бронирование с указанием мин/макс часов»).
    // На бою — из конфигурации точки (IOptions<BookingOptions>); здесь const, чтобы тесты
    // строили контроллер без зависимостей.
    private const int MinReservationHours = 1;
    private const int MaxReservationHours = 10;

    public BookingController(AppDbContext db) => _db = db;

    // GET /api/tables?at=... — обзор занятости всех столов 
    [HttpGet("tables")]
    public async Task<ActionResult<IReadOnlyList<TableOverviewDto>>> ListTables(
        [FromQuery] DateTime? at, CancellationToken ct)
    {
        var moment = at ?? DateTime.UtcNow;

        // Один запрос: стол + первая активная бронь (Confirmed/Seated в окне). Без коллекционной
        // навигации на RestaurantTable — коррелированный подзапрос по TableReservations.
        // Активная бронь на момент у стола максимум одна (пересечения запрещены при создании).
        var rows = await (
            from t in _db.RestaurantTables.AsNoTracking()
            orderby t.Number
            select new
            {
                t.Number,
                t.Capacity,
                Active = (from r in _db.TableReservations
                          where r.RestaurantTableId == t.RestaurantTableId
                             && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                             && r.StartsAt <= moment && moment < r.EndsAt
                          select new TableReservationDto(
                              r.TableReservationId, r.RestaurantTableId, t.Number, t.Capacity,
                              r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
                              r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
                              r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason))
                          .FirstOrDefault()
            }).ToListAsync(ct);

        var result = rows
            .Select(x => new TableOverviewDto(
                x.Number,
                x.Capacity,
                x.Active?.Status switch
                {
                    ReservationStatus.Seated => TableOccupancy.Seated,
                    ReservationStatus.Confirmed => TableOccupancy.Reserved,
                    _ => TableOccupancy.Free,
                },
                x.Active))
            .ToList();
        return Ok(result);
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
        return CreatedAtAction(nameof(GetReservation), new { reservationId = reservation.TableReservationId }, dto);
    }

    // GET /api/reservations/{reservationId} — одна бронь (цель CreatedAtAction из Reserve) 
    [HttpGet("reservations/{reservationId}")]
    public async Task<ActionResult<TableReservationDto>> GetReservation(Guid reservationId, CancellationToken ct)
    {
        var dto = await LoadReservationAsync(reservationId, ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // POST /api/reservations/{reservationId}/cancel — отмена (Confirmed → Cancelled) 
    [HttpPost("reservations/{reservationId}/cancel")]
    public async Task<ActionResult<TableReservationDto>> Cancel(
        Guid reservationId, [FromBody] CancelReservationRequest req, CancellationToken ct)
    {
        var r = await _db.TableReservations.FirstOrDefaultAsync(x => x.TableReservationId == reservationId, ct);
        if (r is null) return NotFound("Reservation not found.");
        if (r.Status is ReservationStatus.Cancelled) return Conflict("Reservation already cancelled.");
        if (r.Status is ReservationStatus.Seated) return Conflict("Cannot cancel a seated reservation.");
        if (r.Status is ReservationStatus.Completed) return Conflict("Cannot cancel a completed reservation.");
        if (r.Status is ReservationStatus.NoShow) return Conflict("Cannot cancel a no-show reservation.");

        var now = DateTime.UtcNow;
        r.Status = ReservationStatus.Cancelled;
        r.EndedAt = now;
        r.CancelReason = req.Reason;
        r.UpdatedAt = now;

        await _db.SaveChangesAsync(ct);
        return Ok(await LoadReservationAsync(reservationId, ct));
    }

    // POST /api/reservations/{reservationId}/status — жизненный цикл
    // Confirmed → Seated, Seated → Completed, Confirmed → NoShow. Cancelled — через /cancel.
    [HttpPost("reservations/{reservationId}/status")]
    public async Task<ActionResult<TableReservationDto>> SetStatus(
        Guid reservationId, [FromBody] SetReservationStatusRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId must not be empty when provided.");

        var r = await _db.TableReservations.FirstOrDefaultAsync(x => x.TableReservationId == reservationId, ct);
        if (r is null) return NotFound("Reservation not found.");
        if (r.Status is ReservationStatus.Cancelled)
            return Conflict("Cancelled reservation status cannot be changed.");

        // Идемпотентность: уже в запрошенном статусе => вернуть текущее (200).
        if (r.Status == req.Status)
            return Ok(await LoadReservationAsync(reservationId, ct));

        var allowed = (r.Status, req.Status) switch
        {
            (ReservationStatus.Confirmed, ReservationStatus.Seated) => true,
            (ReservationStatus.Seated, ReservationStatus.Completed) => true,
            (ReservationStatus.Confirmed, ReservationStatus.NoShow) => true,
            _ => false,
        };
        if (!allowed)
            return Conflict($"Transition {r.Status} → {req.Status} is not allowed.");

        var now = DateTime.UtcNow;
        r.Status = req.Status;
        r.UpdatedAt = now;
        // Терминальные (Completed/NoShow) фиксируют момент окончания.
        if (req.Status is ReservationStatus.Completed or ReservationStatus.NoShow)
            r.EndedAt ??= now;

        await _db.SaveChangesAsync(ct);
        return Ok(await LoadReservationAsync(reservationId, ct));
    }
    private sealed record TableRef(Guid RestaurantTableId, int Capacity);

    private Task<TableRef?> ResolveTableAsync(string tableNumber, CancellationToken ct)
        => _db.RestaurantTables.AsNoTracking()
            .Where(t => t.Number == tableNumber)
            .Select(t => new TableRef(t.RestaurantTableId, t.Capacity))
            .FirstOrDefaultAsync(ct);

    /// <summary>Первая Confirmed/Seated бронь стола, пересекающаяся с окном [from, to)</summary>
    private Task<TableReservation?> FindOverlapAsync(Guid tableId, DateTime from, DateTime to, CancellationToken ct)
        => _db.TableReservations.AsNoTracking()
            .Include(r => r.Table)
            .Where(r => r.RestaurantTableId == tableId
                && (r.Status == ReservationStatus.Confirmed || r.Status == ReservationStatus.Seated)
                && r.StartsAt < to && from < r.EndsAt)
            .OrderBy(r => r.StartsAt)
            .FirstOrDefaultAsync(ct);

    private Task<TableReservationDto?> LoadReservationAsync(Guid reservationId, CancellationToken ct)
        => _db.TableReservations.AsNoTracking()
            .Where(r => r.TableReservationId == reservationId)
            .Select(r => new TableReservationDto(
                r.TableReservationId, r.RestaurantTableId, r.Table!.Number, r.Table!.Capacity,
                r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
                r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
                r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason))
            .FirstOrDefaultAsync(ct);

    /// <summary>Маппинг загруженной сущности (с Table-навигацией) в DTO — для ответа о конфликте</summary>
    private static TableReservationDto ToDto(TableReservation r) => new(
        r.TableReservationId, r.RestaurantTableId, r.Table?.Number, r.Table?.Capacity ?? 0,
        r.StartsAt, r.EndsAt, r.DurationMinutes, r.Status,
        r.GuestName, r.GuestCount, r.Phone, r.Notes, r.OperationId,
        r.CreatedAt, r.UpdatedAt, r.EndedAt, r.CancelReason);
}