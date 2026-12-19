using Microsoft.AspNetCore.Mvc;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("api/modifier-groups")]
public sealed class ModifierGroupsController : ControllerBase
{
    private readonly AppDbContext _db;

    public ModifierGroupsController(AppDbContext db) => _db = db;

    // GET /api/modifier-groups?q=... — поиск по имени (case-insensitive, содержит)
    // Без q — все. С опциями (вложение). Лимит 50.
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ModifierGroupDto>>> Search(
        [FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.ModifierGroups.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
            query = query.Where(g => g.Name.ToLower().Contains(q.ToLower()));

        var rows = await query
            .OrderBy(g => g.Name)
            .Take(50)
            .Select(g => new ModifierGroupDto(
                g.ModifierGroupId, g.Name, g.MinSelect, g.MaxSelect,
                g.Options.OrderBy(o => o.Name)
                    .Select(o => new ModifierOptionDto(o.ModifierOptionId, o.Name, o.PriceDelta, o.AddsAllergens))
                    .ToList()))
            .ToListAsync(ct);
        return Ok(rows);
    }

    // POST /api/modifier-groups — создать группу (с опциями сразу или без)
    // OperationId в домене не хранится (как у Ingredient); каждый POST создаёт новый. Min/Max валидируются
    // сервером: Min < 0, Max < 1, Min > Max → 400.
    [HttpPost]
    public async Task<ActionResult<ModifierGroupDto>> Create(
        [FromBody] CreateModifierGroupRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId is required.");
        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest("Name is required.");
        if (req.MinSelect < 0)
            return BadRequest("MinSelect must be >= 0.");
        if (req.MaxSelect < 1)
            return BadRequest("MaxSelect must be >= 1.");
        if (req.MinSelect > req.MaxSelect)
            return BadRequest("MinSelect must be <= MaxSelect.");

        var group = new ModifierGroup
        {
            ModifierGroupId = Guid.CreateVersion7(),
            Name = req.Name.Trim(),
            MinSelect = req.MinSelect,
            MaxSelect = req.MaxSelect,
            Options = (req.Options ?? [])
                .Select(o => new ModifierOption
                {
                    ModifierOptionId = Guid.CreateVersion7(),
                    Name = o.Name,
                    PriceDelta = o.PriceDelta,
                    AddsAllergens = o.AddsAllergens?.ToList() ?? new(),
                })
                .ToList(),
        };
        _db.ModifierGroups.Add(group);
        await _db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetOne), new { groupId = group.ModifierGroupId }, ToDto(group));
    }

    // POST /api/modifier-groups/{groupId}/options — добавить опцию в существующую группу
    // Группа должна существовать. Возвращает обновлённую группу (с новой опцией).
    [HttpPost("{groupId}/options")]
    public async Task<ActionResult<ModifierGroupDto>> AddOption(
        Guid groupId, [FromBody] CreateModifierOptionRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId is required.");
        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest("Name is required.");

        var group = await _db.ModifierGroups
            .Include(g => g.Options)
            .FirstOrDefaultAsync(g => g.ModifierGroupId == groupId, ct);
        if (group is null) return NotFound($"Modifier group {groupId} not found.");

        var option = new ModifierOption
        {
            ModifierOptionId = Guid.CreateVersion7(),
            ModifierGroupId = groupId,
            Name = req.Name.Trim(),
            PriceDelta = req.PriceDelta,
            AddsAllergens = req.AddsAllergens?.ToList() ?? new(),
        };

        _db.Add(option);
        await _db.SaveChangesAsync(ct);

        return Ok(ToDto(group));
    }

    // GET /api/modifier-groups/{groupId} — одна группа (цель CreatedAtAction)
    [HttpGet("{groupId}")]
    public async Task<ActionResult<ModifierGroupDto>> GetOne(Guid groupId, CancellationToken ct)
    {
        var g = await _db.ModifierGroups.AsNoTracking()
            .Include(x => x.Options)
            .FirstOrDefaultAsync(x => x.ModifierGroupId == groupId, ct);
        return g is null ? NotFound() : Ok(ToDto(g));
    }

    private static ModifierGroupDto ToDto(ModifierGroup g) => new(
        g.ModifierGroupId, g.Name, g.MinSelect, g.MaxSelect,
        g.Options.OrderBy(o => o.Name)
            .Select(o => new ModifierOptionDto(o.ModifierOptionId, o.Name, o.PriceDelta, o.AddsAllergens))
            .ToList());
}