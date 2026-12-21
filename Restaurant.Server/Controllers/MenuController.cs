using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Server.Services;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Server.Controllers;

[ApiController]
[Route("api/menu")]
public sealed class MenuController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IDishImageStore _images;
    private readonly ILogger<MenuController> _log;

    public MenuController(AppDbContext db, IDishImageStore images, ILogger<MenuController> log)
    {
        _db = db;
        _images = images;
        _log = log;
    }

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

    // === Эндпоинты шефа (приложение шеф-повара) ===

    // GET /api/menu/dishes?status=...
    // Каталог блюд для шефа: ВСЕ (включая Draft/Archived), а не только Approved. ?status= — фильтр
    // (draft/approved/archived). Без фильтра — все, по категории/имени. Для формы «Добавить блюдо»
    // нужно видеть, что уже есть (чтобы не завести дубликат по Code).
    [HttpGet("dishes")]
    public async Task<ActionResult<IReadOnlyList<DishFullDto>>> ListDishes(
        [FromQuery] string? status, CancellationToken ct)
    {
        var query = _db.Dishes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)
            && Enum.TryParse<PublicationStatus>(status, ignoreCase: true, out var st))
            query = query.Where(d => d.Status == st);

        var rows = await query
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
        return Ok(rows);
    }

    // GET /api/menu/dishes/{dishId} — одно блюдо (для формы просмотра/редактирования шефом).
    [HttpGet("dishes/{dishId}")]
    public async Task<ActionResult<DishFullDto>> GetDish(Guid dishId, CancellationToken ct)
    {
        var dto = await _db.Dishes.AsNoTracking()
            .Where(d => d.DishId == dishId)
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
            .FirstOrDefaultAsync(ct);
        return dto is null ? NotFound() : Ok(dto);
    }

    // POST /api/menu/dishes — создать блюдо (multipart: «dish»=JSON, «image»=опционально фото).
    // Status всегда Draft (публикация/апрув — отдельный флоу). Code уникален (на бою — unique-индекс;
    // здесь проверяем запросом). ModifierGroupIds — ссылки на существующие группы; несуществующий → 400.
    // RecipeLines — опциональная техкарта (gross/net); ингредиенты должны существовать.
    [HttpPost("dishes")]
    public async Task<ActionResult<DishFullDto>> CreateDish(CancellationToken ct)
    {
        // Multipart: читаем часть «dish» (JSON) и «image» (опционально).
        var form = await Request.ReadFormAsync(ct);
        if (!form.TryGetJsonPart("dish", out CreateDishRequest? req, out var jsonErr))
            return BadRequest(jsonErr);

        var validation = Validate(req!);
        if (validation is not null) return BadRequest(validation);

        // Уникальность Code (на бою — DB unique-индекс; здесь запрос, чтобы вернуть понятную ошибку).
        var codeExists = await _db.Dishes.AsNoTracking()
            .AnyAsync(d => d.Code == req!.Code, ct);
        if (codeExists)
            return Conflict($"Dish with code '{req.Code}' already exists.");

        // Проверка групп модификаторов: все ID должны существовать.
        var groupIds = (req!.ModifierGroupIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (groupIds.Count > 0)
        {
            var found = await _db.ModifierGroups.AsNoTracking()
                .Where(g => groupIds.Contains(g.ModifierGroupId))
                .Select(g => g.ModifierGroupId)
                .ToListAsync(ct);
            var missing = groupIds.Except(found).ToList();
            if (missing.Count != 0)
                return BadRequest($"Modifier groups not found: {string.Join(", ", missing)}.");
        }

        // Фото (опционально): сохраняем через IDishImageStore → ImageKey. dishId генерируем
        // ЗАРАНЕЕ — один и тот же идентификатор нужен и фото (очередь загрузки в облако),
        // и создаваемой сущности.
        var dishId = Guid.CreateVersion7();
        string? imageKey = null;
        if (form.TryGetImagePart("image", out var img))
        {
            imageKey = await _images.SaveAsync(dishId, img!.Value.Stream, img.Value.ContentType, ct);
        }

        var now = DateTime.UtcNow;
        var dish = new Dish
        {
            DishId = dishId,
          Code = req.Code,
            Name = req.Name.Trim(),
            NameEn = req.NameEn,
            Description = req.Description,
            ItemType = req.ItemType,
            Category = req.Category,
            Station = req.Station,
            Status = PublicationStatus.Draft,   // ВСЕГДА Draft — публикация отдельным флоу.
            BasePrice = req.BasePrice,
            VatRate = req.VatRate,
            PaymentSubject = req.PaymentSubject,
            AgeRestriction = req.AgeRestriction,
            AbvPercent = req.AbvPercent,
            CookTimeMin = req.CookTimeMin,
            ImageKey = imageKey,
            Allergens = req.Allergens?.ToList() ?? new(),
            MayContain = req.MayContain?.ToList() ?? new(),
            Additives = req.Additives?.ToList() ?? new(),
            Tags = req.Tags?.ToList() ?? new(),
            ContainsGmo = req.ContainsGmo,
            IsChildrenMenu = req.IsChildrenMenu,
            CanDeliver = req.CanDeliver,
            Version = 1,
            UpdatedAt = now,
            DishModifierGroups = groupIds
                .Select(id => new DishModifierGroup { ModifierGroupId = id })
                .ToList(),
        };

        // Техкарта (опционально): одна Recipe (Version=1, IsActive=true) + RecipeLines.
        if (req.RecipeLines is { Count: > 0 })
        {
            var ingredientIds = req.RecipeLines.Select(r => r.IngredientId).Distinct().ToList();
            var foundIng = await _db.Ingredients.AsNoTracking()
                .Where(i => ingredientIds.Contains(i.IngredientId))
                .Select(i => i.IngredientId)
                .ToListAsync(ct);
            var missingIng = ingredientIds.Except(foundIng).ToList();
            if (missingIng.Count != 0)
                return BadRequest($"Ingredients not found: {string.Join(", ", missingIng)}.");

            dish.Recipes.Add(new Recipe
            {
                RecipeId = Guid.CreateVersion7(),
                Version = 1,
                Yield = 1m,                 // 1 порция; на бою — задаётся шефом отдельно.
                YieldUnit = Unit.Gram,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now,
                RecipeLines = req.RecipeLines
                    .Select(rl => new RecipeLine
                    {
                        IngredientId = rl.IngredientId,
                        Gross = rl.Gross,
                        Net = rl.Net,
                        Unit = rl.Unit,
                    })
                    .ToList(),
            });
        }

        _db.Dishes.Add(dish);
        await _db.SaveChangesAsync(ct);

        var dto = await LoadDishAsync(dish.DishId, ct);
        return CreatedAtAction(nameof(GetDish), new { dishId = dish.DishId }, dto);
    }

    // POST /api/menu/dishes/{dishId}/image — загрузить/заменить фото блюда отдельно.
    // Multipart с одной частью «image». Возвращает ключ; кладётся в Dish.ImageKey.
    [HttpPost("dishes/{dishId}/image")]
    public async Task<ActionResult<DishImageDto>> UploadDishImage(Guid dishId, CancellationToken ct)
    {
        var dish = await _db.Dishes.FirstOrDefaultAsync(d => d.DishId == dishId, ct);
        if (dish is null) return NotFound($"Dish {dishId} not found.");

        var form = await Request.ReadFormAsync(ct);
        if (!form.TryGetImagePart("image", out var img))
            return BadRequest("Image part 'image' is required.");

        var key = await _images.SaveAsync(dishId, img!.Value.Stream, img.Value.ContentType, ct);
        if (key is null)
            return BadRequest("Image is empty.");

        dish.ImageKey = key;
        dish.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new DishImageDto(dishId, key));
    }

    // хелперы

    private static string? Validate(CreateDishRequest req)
    {
        if (req.OperationId == Guid.Empty) return "OperationId is required.";
        if (string.IsNullOrWhiteSpace(req.Code)) return "Code is required.";
        if (string.IsNullOrWhiteSpace(req.Name)) return "Name is required.";
        if (string.IsNullOrWhiteSpace(req.Category)) return "Category is required.";
        if (req.BasePrice <= 0) return "BasePrice must be > 0.";
        if (req.AgeRestriction is < 0 or > 18) return "AgeRestriction must be 0..18.";
        if (req.RecipeLines is not null)
        {
            foreach (var rl in req.RecipeLines)
            {
                if (rl.Gross <= 0) return "RecipeLine.Gross must be > 0.";
                if (rl.Net <= 0) return "RecipeLine.Net must be > 0.";
                if (rl.Net > rl.Gross) return "RecipeLine.Net must be <= Gross.";
            }
        }
        return null;
    }

    private async Task<DishFullDto?> LoadDishAsync(Guid dishId, CancellationToken ct)
        => await _db.Dishes.AsNoTracking()
            .Where(d => d.DishId == dishId)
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
            .FirstOrDefaultAsync(ct);
}

/// <summary>Расширения чтения multipart-частей формы (JSON + изображение).</summary>
file static class FormFileExtensions
{
    /// <summary>Прочитать часть «dish» как JSON → CreateDishRequest. Сервер шлёт enum'ы строками
    /// (JsonStringEnumConverter в Program.cs), поэтому парсим с тем же конвертером.</summary>
    public static bool TryGetJsonPart<T>(this IFormCollection form, string name,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? value, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out string? error) where T : class
    {
        error = null;
        value = null;
        var file = form.Files.FirstOrDefault(f => f.Name == name);
        if (file is null || file.Length == 0)
        {
            error = $"Part '{name}' (JSON) is required.";
            return false;
        }
        try
        {
            var opts = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
            using var stream = file.OpenReadStream();
            value = JsonSerializer.Deserialize<T>(stream, opts);
            if (value is null) { error = $"Part '{name}' deserialized to null."; return false; }
            return true;
        }
        catch (JsonException ex)
        {
            error = $"Part '{name}' is not valid JSON: {ex.Message}";
            return false;
        }
    }

    /// <summary>Прочитать часть «image» как поток + content-type. Опциональная для CreateDish,
    /// обязательная для UploadDishImage (наличие проверяет вызывающий).</summary>
    public static bool TryGetImagePart(this IFormCollection form, string name,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out (Stream Stream, string ContentType)? img)
    {
        img = null;
        var file = form.Files.FirstOrDefault(f => f.Name == name);
        if (file is null || file.Length == 0) return false;
        img = (file.OpenReadStream(), file.ContentType);
        return true;
    }
}
