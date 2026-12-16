using Microsoft.AspNetCore.Mvc;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("api/ingredients")]
public sealed class IngredientsController : ControllerBase
{
    private readonly AppDbContext _db;

    public IngredientsController(AppDbContext db) => _db = db;

    //  GET /api/ingredients?q=... — поиск по имени (case-insensitive, содержит) 
    // Без q — все, по имени. Лимит 50 — autocomplete не должен вернуть тысячи строк; на бою — пагинация.
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<IngredientDto>>> Search(
        [FromQuery] string? q, CancellationToken ct)
    {
        var query = _db.Ingredients.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q))
            query = query.Where(i => i.Name.ToLower().Contains(q.ToLower()));

        var rows = await query
            .OrderBy(i => i.Name)
            .Take(50)
            .Select(i => new IngredientDto(
                i.IngredientId, i.Name, i.Kind, i.Unit,
                i.Allergens, i.ContainsGmo,
                i.ProteinPer100, i.FatPer100, i.CarbsPer100, i.KcalPer100,
                i.Version, i.UpdatedAt))
            .ToListAsync(ct);
        return Ok(rows);
    }

    //  POST /api/ingredients — создать 
    // БЖУ — nullable: не для всех ингредиентов известны (напр., соль — только наличие). Allergens —
    // список строк-аллергенов из справочника; валидация значений — на бою (здесь принимаем как есть).
    //
    // Идемпотентность: доменный Ingredient не имеет OperationId-колонки, поэтому каждый POST создаёт
    // новый. Дублирование по имени НЕ запрещаем — ингредиенты могут различаться поставщиком/БЖУ
    // (уточняется шефом). Если нужна идемпотентность — добавьте OperationId в модель + уникальный индекс.
    [HttpPost]
    public async Task<ActionResult<IngredientDto>> Create([FromBody] CreateIngredientRequest req, CancellationToken ct)
    {
        if (req.OperationId == Guid.Empty)
            return BadRequest("OperationId is required.");
        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest("Name is required.");

        var now = DateTime.UtcNow;
        var ingredient = new Ingredient
        {
            IngredientId = Guid.CreateVersion7(),
            Name = req.Name.Trim(),
            Kind = req.Kind,
            Unit = req.Unit,
            Allergens = req.Allergens?.ToList() ?? new(),
            ContainsGmo = req.ContainsGmo,
            ProteinPer100 = req.ProteinPer100,
            FatPer100 = req.FatPer100,
            CarbsPer100 = req.CarbsPer100,
            KcalPer100 = req.KcalPer100,
            Version = 1,
            UpdatedAt = now,
        };
        _db.Ingredients.Add(ingredient);
        await _db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetOne), new { ingredientId = ingredient.IngredientId },
            ToDto(ingredient));
    }

    //  GET /api/ingredients/{ingredientId} — один (цель CreatedAtAction) 
    [HttpGet("{ingredientId}")]
    public async Task<ActionResult<IngredientDto>> GetOne(Guid ingredientId, CancellationToken ct)
    {
        var i = await _db.Ingredients.AsNoTracking()
            .FirstOrDefaultAsync(x => x.IngredientId == ingredientId, ct);
        return i is null ? NotFound() : Ok(ToDto(i));
    }

    private static IngredientDto ToDto(Ingredient i) => new(
        i.IngredientId, i.Name, i.Kind, i.Unit,
        i.Allergens, i.ContainsGmo,
        i.ProteinPer100, i.FatPer100, i.CarbsPer100, i.KcalPer100,
        i.Version, i.UpdatedAt);
}