using Microsoft.AspNetCore.Mvc;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("api/stoplist")]
public sealed class StopListController : ControllerBase
{
    private readonly AppDbContext _db;

    public StopListController(AppDbContext db) => _db = db;

    //  GET /api/stoplist — текущий стоп-лист 
    // JOIN к Dish за именем/кодом (стоп-лист хранит только MenuItemId). По дате создания — новые сверху.
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<StopListItemDto>>> List(CancellationToken ct)
    {
        var rows = await (
            from s in _db.StopList.AsNoTracking()
            join d in _db.Dishes.AsNoTracking() on s.MenuItemId equals d.DishId into dj
            from d in dj.DefaultIfEmpty()
            orderby s.CreatedAt descending
            select new StopListItemDto(
                s.MenuItemId,
                d != null ? d.Name : "",
                d != null ? d.Code : "",
                s.Reason,
                s.CreatedAt,
                s.CreatedBy)
        ).ToListAsync(ct);
        return Ok(rows);
    }

    //  POST /api/stoplist — добавить/обновить (upsert по MenuItemId) 
    // Блюдо должно существовать (любой статус — стоп-лист может касаться и Draft, хотя обычно Approved).
    // Если уже в стоп-листе → обновить Reason (если задан), вернуть 200. Иначе создать, 201.
    [HttpPost]
    public async Task<ActionResult<StopListItemDto>> Add([FromBody] AddToStopListRequest req, CancellationToken ct)
    {
        if (req.MenuItemId == Guid.Empty)
            return BadRequest("MenuItemId is required.");

        var dish = await _db.Dishes.AsNoTracking()
            .Where(d => d.DishId == req.MenuItemId)
            .Select(d => new { d.Name, d.Code })
            .FirstOrDefaultAsync(ct);
        if (dish is null)
            return NotFound($"Dish {req.MenuItemId} not found.");

        var now = DateTime.UtcNow;
        var createdBy = ResolveUser();

        var existing = await _db.StopList.FirstOrDefaultAsync(s => s.MenuItemId == req.MenuItemId, ct);
        if (existing is not null)
        {
            // Upsert: обновляем причину, если задана (иначе оставляем прежнюю). CreatedAt/CreatedBy не трогаем.
            if (req.Reason is not null)
                existing.Reason = req.Reason;
            await _db.SaveChangesAsync(ct);
            return Ok(ToDto(existing, dish.Name, dish.Code));
        }

        var row = new StopList
        {
            MenuItemId = req.MenuItemId,
            Reason = req.Reason,
            CreatedAt = now,
            CreatedBy = createdBy,
        };
        _db.StopList.Add(row);
        await _db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetOne), new { menuItemId = req.MenuItemId }, ToDto(row, dish.Name, dish.Code));
    }

    //  GET /api/stoplist/{menuItemId} — одна строка (цель CreatedAtAction из Add) 
    [HttpGet("{menuItemId}")]
    public async Task<ActionResult<StopListItemDto>> GetOne(Guid menuItemId, CancellationToken ct)
    {
        var row = await (
            from s in _db.StopList.AsNoTracking()
            join d in _db.Dishes.AsNoTracking() on s.MenuItemId equals d.DishId into dj
            from d in dj.DefaultIfEmpty()
            where s.MenuItemId == menuItemId
            select new { s, d }).FirstOrDefaultAsync(ct);
        if (row is null) return NotFound();
        return Ok(ToDto(row.s, row.d?.Name ?? "", row.d?.Code ?? ""));
    }

    //  PATCH /api/stoplist/{menuItemId} — изменить причину 
    // null в Reason → очистить причину (стоп без причины). Блюда нет в стоп-листе → 404.
    [HttpPatch("{menuItemId}")]
    public async Task<ActionResult<StopListItemDto>> UpdateReason(
        Guid menuItemId, [FromBody] UpdateStopListRequest req, CancellationToken ct)
    {
        var row = await _db.StopList.FirstOrDefaultAsync(s => s.MenuItemId == menuItemId, ct);
        if (row is null) return NotFound("Dish is not in the stop list.");

        row.Reason = req.Reason;
        await _db.SaveChangesAsync(ct);

        var dish = await _db.Dishes.AsNoTracking()
            .Where(d => d.DishId == menuItemId)
            .Select(d => new { d.Name, d.Code })
            .FirstOrDefaultAsync(ct);
        return Ok(ToDto(row, dish?.Name ?? "", dish?.Code ?? ""));
    }

    //  DELETE /api/stoplist/{menuItemId} — убрать из стоп-листа 
    // Идемпотентно: нет строки → 204 (повтор удаления безопасен, как у DELETE по контракту).
    [HttpDelete("{menuItemId}")]
    public async Task<IActionResult> Remove(Guid menuItemId, CancellationToken ct)
    {
        var row = await _db.StopList.FirstOrDefaultAsync(s => s.MenuItemId == menuItemId, ct);
        if (row is null) return NoContent();

        _db.StopList.Remove(row);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    private Guid ResolveUser()
    {
        // X-User-Id: Guid текущего сотрудника. Нет заголовка → Guid.Empty (помечается unknown в логах/аудите).
        // На бою — User.FindFirst(ClaimTypes.NameIdentifier) из JWT.
        var h = HttpContext.Request.Headers["X-User-Id"].FirstOrDefault();
        return Guid.TryParse(h, out var id) ? id : Guid.Empty;
    }

    private static StopListItemDto ToDto(StopList s, string name, string code) => new(
        s.MenuItemId, name, code, s.Reason, s.CreatedAt, s.CreatedBy);
}