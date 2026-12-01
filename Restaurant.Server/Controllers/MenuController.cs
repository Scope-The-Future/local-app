using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("api/menu")]
public sealed class MenuController : ControllerBase
{
    private readonly AppDbContext _db;

    public MenuController(AppDbContext db) => _db = db;

    // GET /api/menu
    // One-shot payload: грузится клиентом один раз на смену, кэшируется локально.
    // Свежесть IsAvailable/LocalPrice НЕ здесь — см. GetAvailability.
    [HttpGet]
    public async Task<ActionResult<MenuDto>> Get(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Текущее меню: Approved, в окне действия; если несколько — последнее по Version.
        var menu = await _db.Menus
            .AsNoTracking()
            .Where(m => m.Status == PublicationStatus.Approved
                && m.EffectiveFrom <= today
                && (m.EffectiveTo == null || today <= m.EffectiveTo))
            .OrderByDescending(m => m.Version)
            .FirstOrDefaultAsync(ct);
        if (menu is null)
            return NotFound("No approved menu in effect.");

        // Блюда каталога (Approved) + ссылки на группы модификаторов (ID, не вложения)
        var dishes = await _db.Dishes
            .AsNoTracking()
            .Where(d => d.Status == PublicationStatus.Approved)
            .OrderBy(d => d.Category).ThenBy(d => d.Name)
            .Select(d => new DishFullDto(
                d.DishId, d.Code, d.Name, d.NameEn, d.Description,
                d.ItemType, d.Category, d.Station, d.Status,
                d.BasePrice, d.VatRate, d.PaymentSubject,
                d.AgeRestriction, d.AbvPercent, d.CookTimeMin, d.ImageKey,
                d.Allergens, d.MayContain, d.Additives, d.Tags,
                d.ContainsGmo, d.IsChildrenMenu, d.CanDeliver,
                d.Version, d.UpdatedAt,
                d.DishModifierGroups.Select(dmg => dmg.ModifierGroupId).ToList()
            ))
            .ToListAsync(ct);

        // Уникальные группы модификаторов, на которые ссылается хоть одно Approved-блюдо.
        // EXISTS-подзапрос транслируется в SQL — без in-memory HashSet и IN-листа.
        var groups = await _db.ModifierGroups
            .AsNoTracking()
            .Where(g => g.DishModifierGroups.Any(dmg => dmg.Dish.Status == PublicationStatus.Approved))
            .OrderBy(g => g.Name)
            .Select(g => new ModifierGroupDto(
                g.ModifierGroupId, g.Name, g.MinSelect, g.MaxSelect,
                g.Options
                    .OrderBy(o => o.Name)
                    .Select(o => new ModifierOptionDto(
                        o.ModifierOptionId, o.Name, o.PriceDelta, o.AddsAllergens
                    ))
                    .ToList()
            ))
            .ToListAsync(ct);

        return Ok(new MenuDto(
            menu.MenuId, menu.Name, menu.Version, menu.Status,
            menu.EffectiveFrom, menu.EffectiveTo, menu.Currency,
            dishes, groups
        ));
    }

    // GET /api/menu/availability
    // Свежий слой точки: IsAvailable + LocalPrice по каждому блюду
    [HttpGet("availability")]
    public async Task<ActionResult<IReadOnlyList<DishAvailabilityDto>>> GetAvailability(CancellationToken ct)
    {
        var list = await _db.Dishes
            .AsNoTracking()
            .Where(d => d.Status == PublicationStatus.Approved)
            .OrderBy(d => d.Category).ThenBy(d => d.Name)
            .Select(d => new DishAvailabilityDto(
                d.DishId,
                d.MenuOverride == null || d.MenuOverride.IsAvailable,
                d.MenuOverride != null ? d.MenuOverride.LocalPrice : null
            ))
            .ToListAsync(ct);

        return Ok(list);
    }
}