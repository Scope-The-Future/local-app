using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Server.Controllers;
using Restaurant.Server.Services;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Server.Tests;

public static class ChefTestIds
{
    public static readonly Guid NewDish = Guid.Parse("77777777-7777-4777-8777-777777777777");
    public static readonly Guid ExistingDish = Guid.Parse("88888888-8888-4888-8888-888888888888");
    public static readonly Guid Ingredient1 = Guid.Parse("a1111111-1111-4111-8111-111111111111");
    public static readonly Guid Ingredient2 = Guid.Parse("a2222222-2222-4222-8222-222222222222");
    public static readonly Guid ModifierGroup1 = Guid.Parse("b3333333-3333-4333-8333-333333333333");
}

/// <summary>In-memory IDishImageStore: сохраняет «фото» в словарь, возвращает детерминированный ключ.
/// Не трогает диск — тесты не зависят от файловой системы. Запоминает, что сохранялось (для assert).</summary>
public sealed class FakeDishImageStore : IDishImageStore
{
    public Dictionary<string, byte[]> Saved { get; } = new();
    public int SaveCount { get; private set; }

    public Task<string?> SaveAsync(Stream content, string contentType, CancellationToken ct)
    {
        if (content is null) return Task.FromResult<string?>(null);
        using var mem = new MemoryStream();
        content.CopyTo(mem);
        if (mem.Length == 0) return Task.FromResult<string?>(null);
        SaveCount++;
        var key = $"img-{SaveCount}.jpg";
        Saved[key] = mem.ToArray();
        return Task.FromResult<string?>(key);
    }
}

/// <summary>
/// System-Under-Test для эндпоинтов шефа: свежая SQLite-БД + Ingredients/ModifierGroups/Menu
/// контроллеры. MenuController принимает FakeDishImageStore. Сеем ингредиенты и группу модификаторов
/// (для тестов привязки в CreateDish). Multipart-форму для CreateDish/UploadDishImage строит
/// <see cref="BuildDishForm"/> / <see cref="BuildImageForm"/> и кладёт в ControllerContext.HttpContext.
/// </summary>
public sealed class ChefSut : IDisposable
{
    public SqliteTestDb Db { get; }
    public FakeDishImageStore Images { get; }
    public IngredientsController Ingredients { get; }
    public ModifierGroupsController ModifierGroups { get; }
    public MenuController Menu { get; }

    public ChefSut()
    {
        Db = new SqliteTestDb();
        Images = new FakeDishImageStore();
        using (var seed = Db.NewSeedContext())
        {
            // Уже Approved-блюдо (Borsch из TestIds) — для проверки, что шеф видит ВСЕ блюда в ListDishes.
            // Дополнительно сеем ингредиенты и группу модификаторов для привязки в CreateDish.
            seed.Ingredients.AddRange(
                new Ingredient { IngredientId = ChefTestIds.Ingredient1, Name = "Говядина", Kind = IngredientKind.Raw, Unit = Unit.Gram, Version = 1, UpdatedAt = DateTime.UtcNow },
                new Ingredient { IngredientId = ChefTestIds.Ingredient2, Name = "Лук", Kind = IngredientKind.Raw, Unit = Unit.Gram, Version = 1, UpdatedAt = DateTime.UtcNow });
            seed.ModifierGroups.Add(new ModifierGroup
            {
                ModifierGroupId = ChefTestIds.ModifierGroup1,
                Name = "Степень прожарки",
                MinSelect = 1,
                MaxSelect = 1,
                Options = new()
                {
                    new ModifierOption { ModifierOptionId = Guid.NewGuid(), ModifierGroupId = ChefTestIds.ModifierGroup1, Name = "Medium", PriceDelta = 0m },
                    new ModifierOption { ModifierOptionId = Guid.NewGuid(), ModifierGroupId = ChefTestIds.ModifierGroup1, Name = "Well-done", PriceDelta = 0m },
                }
            });
            seed.SaveChanges();
        }
        Ingredients = new IngredientsController(Db.Db);
        ModifierGroups = new ModifierGroupsController(Db.Db);
        Menu = new MenuController(Db.Db, Images, NullLogger<MenuController>.Instance);
    }

    public void Dispose() => Db.Dispose();

    public void SetCreateDishForm(CreateDishRequest dish, byte[]? image = null)
    {
        var files = new FormFileCollection();

        var json = JsonSerializer.Serialize(dish, JsonOpts);
        files.Add(JsonFormFile("dish", json, "application/json"));

        if (image is not null)
        {
            files.Add(BytesFormFile("image", image, "image/jpeg"));
        }

        var form = new FormCollection(
            new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>(),
            files);

        AttachFormTo(Menu, form);
    }

    public void SetUploadImageForm(byte[] image)
    {
        var files = new FormFileCollection
        {
            BytesFormFile("image", image, "image/jpeg")
        };

        var form = new FormCollection(
            new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>(),
            files);

        AttachFormTo(Menu, form);
    }
    private static void AttachFormTo(ControllerBase c, IFormCollection form)
    {
        // DefaultHttpContext не имеет Form-свойства напрямую: форма подставляется через IFormFeature
        // в Features. Тогда и Request.Form, и Request.ReadFormAsync вернут её (FormFeature с уже
        // прочитанной формой — ReadFormAsync отдаст её без повторного парсинга).
        var ctx = new DefaultHttpContext();
        var formFeature = new FormFeature(form);
        ctx.Features.Set<IFormFeature>(formFeature);
        ctx.Request.ContentType = "multipart/form-data; boundary=----test";
        ctx.Request.Method = "POST";
        c.ControllerContext = new ControllerContext { HttpContext = ctx };
    }

    private static FormFile JsonFormFile(string name, string json, string contentType)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var stream = new MemoryStream(bytes);
        var file = new FormFile(stream, 0, bytes.Length, name, $"{name}.json")
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };
        file.ContentDisposition = $"form-data; name=\"{name}\"; filename=\"{name}.json\"";
        return file;
    }

    private static FormFile BytesFormFile(string name, byte[] data, string contentType)
    {
        var stream = new MemoryStream(data);
        var file = new FormFile(stream, 0, data.Length, name, $"{name}.bin")
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };
        file.ContentDisposition = $"form-data; name=\"{name}\"; filename=\"{name}.bin\"";
        return file;
    }

    private static JsonSerializerOptions JsonOpts => new() { Converters = { new JsonStringEnumConverter() } };
}

public class MenuChefTests
{
    // ----------------- CreateDish -----------------

    [Fact]
    public async Task CreateDish_HappyPath_Returns201_StatusDraft()
    {
        using var sut = new ChefSut();
        var req = NewDishRequest(code: "steak", name: "Стейк рибай");
        sut.SetCreateDishForm(req);

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(201, result.Status());
        var dto = result.Get<DishFullDto>();
        Assert.Equal("steak", dto.Code);
        Assert.Equal("Стейк рибай", dto.Name);
        Assert.Equal(PublicationStatus.Draft, dto.Status);   // ВСЕГДА Draft
        Assert.Equal(1, dto.Version);
        Assert.Equal(Station.Kitchen, dto.Station);
        Assert.Equal(1250m, dto.BasePrice);
    }

    [Fact]
    public async Task CreateDish_WithImage_SavesImage_SetsImageKey()
    {
        using var sut = new ChefSut();
        var req = NewDishRequest(code: "burger", name: "Бургер");
        var imgBytes = new byte[] { 1, 2, 3, 4, 5 };   // «фото»
        sut.SetCreateDishForm(req, imgBytes);

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(201, result.Status());
        var dto = result.Get<DishFullDto>();
        Assert.NotNull(dto.ImageKey);
        Assert.Equal(1, sut.Images.SaveCount);
        Assert.True(sut.Images.Saved.ContainsKey(dto.ImageKey!));
    }

    [Fact]
    public async Task CreateDish_WithoutImage_ImageKeyNull()
    {
        using var sut = new ChefSut();
        sut.SetCreateDishForm(NewDishRequest(code: "soup", name: "Суп"));

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(201, result.Status());
        Assert.Null(result.Get<DishFullDto>().ImageKey);
        Assert.Equal(0, sut.Images.SaveCount);
    }

    [Fact]
    public async Task CreateDish_DuplicateCode_Returns409()
    {
        using var sut = new ChefSut();
        // Borsch (code "borsch") уже в сидах.
        sut.SetCreateDishForm(NewDishRequest(code: "borsch", name: "Другой борщ"));

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(409, result.Status());
    }

    [Fact]
    public async Task CreateDish_MissingCode_Returns400()
    {
        using var sut = new ChefSut();
        var req = NewDishRequest(code: "", name: "Без кода");
        sut.SetCreateDishForm(req);

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task CreateDish_NegativePrice_Returns400()
    {
        using var sut = new ChefSut();
        var req = NewDishRequest(code: "x", name: "X") with { BasePrice = -5m };
        sut.SetCreateDishForm(req);

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task CreateDish_AttachesExistingModifierGroups()
    {
        using var sut = new ChefSut();
        var req = NewDishRequest(code: "steak2", name: "Стейк") with
        {
            ModifierGroupIds = new[] { ChefTestIds.ModifierGroup1 }
        };
        sut.SetCreateDishForm(req);

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(201, result.Status());
        var dto = result.Get<DishFullDto>();
        Assert.Single(dto.ModifierGroupIds);
        Assert.Equal(ChefTestIds.ModifierGroup1, dto.ModifierGroupIds[0]);
    }

    [Fact]
    public async Task CreateDish_UnknownModifierGroup_Returns400()
    {
        using var sut = new ChefSut();
        var req = NewDishRequest(code: "steak3", name: "Стейк") with
        {
            ModifierGroupIds = new[] { Guid.NewGuid() }
        };
        sut.SetCreateDishForm(req);

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task CreateDish_WithRecipe_ExistingIngredients_SavesRecipe()
    {
        using var sut = new ChefSut();
        var req = NewDishRequest(code: "goulash", name: "Гуляш") with
        {
            RecipeLines = new[]
            {
                new RecipeLineInput(ChefTestIds.Ingredient1, Gross: 200m, Net: 150m, Unit: Unit.Gram),
                new RecipeLineInput(ChefTestIds.Ingredient2, Gross: 50m, Net: 40m, Unit: Unit.Gram),
            }
        };
        sut.SetCreateDishForm(req);

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(201, result.Status());
    }

    [Fact]
    public async Task CreateDish_WithRecipe_UnknownIngredient_Returns400()
    {
        using var sut = new ChefSut();
        var req = NewDishRequest(code: "goulash2", name: "Гуляш") with
        {
            RecipeLines = new[]
            {
                new RecipeLineInput(Guid.NewGuid(), Gross: 100m, Net: 80m, Unit: Unit.Gram),
            }
        };
        sut.SetCreateDishForm(req);

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task CreateDish_MissingDishPart_Returns400()
    {
        using var sut = new ChefSut();
        sut.SetCreateDishForm(null!, image: new byte[] { 1, 2 });

        var result = await sut.Menu.CreateDish(default);

        Assert.Equal(400, result.Status());
    }

    // ----------------- ListDishes / GetDish -----------------

    [Fact]
    public async Task ListDishes_NoFilter_ReturnsAll_IncludingDraft()
    {
        using var sut = new ChefSut();
        // Засеем Draft-блюдо (каталог шефа видит ВСЕ, не только Approved).
        using (var seed = sut.Db.NewSeedContext())
        {
            seed.Dishes.Add(new Dish { DishId = ChefTestIds.ExistingDish, Code = "draft1", Name = "Черновик", Category = "mains", Station = Station.Kitchen, BasePrice = 100m, Status = PublicationStatus.Draft, Version = 1, UpdatedAt = DateTime.UtcNow });
            seed.SaveChanges();
        }

        var result = await sut.Menu.ListDishes(null, default);

        Assert.Equal(200, result.Status());
        var list = result.Get<IReadOnlyList<DishFullDto>>();
        Assert.Contains(list, d => d.DishId == TestIds.Borsch && d.Status == PublicationStatus.Approved);
        Assert.Contains(list, d => d.DishId == ChefTestIds.ExistingDish && d.Status == PublicationStatus.Draft);
    }

    [Fact]
    public async Task ListDishes_FilterByStatus_Draft_OnlyDraft()
    {
        using var sut = new ChefSut();
        using (var seed = sut.Db.NewSeedContext())
        {
            seed.Dishes.Add(new Dish { DishId = ChefTestIds.ExistingDish, Code = "draft1", Name = "Черновик", Category = "mains", Station = Station.Kitchen, BasePrice = 100m, Status = PublicationStatus.Draft, Version = 1, UpdatedAt = DateTime.UtcNow });
            seed.SaveChanges();
        }

        var result = await sut.Menu.ListDishes("draft", default);

        Assert.Equal(200, result.Status());
        var list = result.Get<IReadOnlyList<DishFullDto>>();
        Assert.All(list, d => Assert.Equal(PublicationStatus.Draft, d.Status));
        Assert.Contains(list, d => d.DishId == ChefTestIds.ExistingDish);
    }

    [Fact]
    public async Task GetDish_Existing_Returns200()
    {
        using var sut = new ChefSut();

        var result = await sut.Menu.GetDish(TestIds.Borsch, default);

        Assert.Equal(200, result.Status());
        Assert.Equal("Борщ", result.Get<DishFullDto>().Name);
    }

    [Fact]
    public async Task GetDish_Unknown_Returns404()
    {
        using var sut = new ChefSut();

        var result = await sut.Menu.GetDish(Guid.NewGuid(), default);

        Assert.Equal(404, result.Status());
    }

    // ----------------- UploadDishImage -----------------

    [Fact]
    public async Task UploadDishImage_ExistingDish_SetsImageKey()
    {
        using var sut = new ChefSut();
        var before = await sut.Menu.GetDish(TestIds.Borsch, default);
        Assert.Null(before.Get<DishFullDto>().ImageKey);   // изначально без фото

        sut.SetUploadImageForm(new byte[] { 9, 8, 7, 6 });
        var result = await sut.Menu.UploadDishImage(TestIds.Borsch, default);

        Assert.Equal(200, result.Status());
        var dto = result.Get<DishImageDto>();
        Assert.Equal(TestIds.Borsch, dto.DishId);
        Assert.NotNull(dto.ImageKey);
        Assert.Equal(1, sut.Images.SaveCount);

        // Persisted: повторный GetDish видит ключ.
        var after = await sut.Menu.GetDish(TestIds.Borsch, default);
        Assert.Equal(dto.ImageKey, after.Get<DishFullDto>().ImageKey);
    }

    [Fact]
    public async Task UploadDishImage_UnknownDish_Returns404()
    {
        using var sut = new ChefSut();
        sut.SetUploadImageForm(new byte[] { 1 });

        var result = await sut.Menu.UploadDishImage(Guid.NewGuid(), default);

        Assert.Equal(404, result.Status());
    }

    // ----------------- Ingredients -----------------

    [Fact]
    public async Task Ingredient_Create_HappyPath_Returns201()
    {
        using var sut = new ChefSut();
        var req = new CreateIngredientRequest(
            Guid.NewGuid(), "Свинина", IngredientKind.Raw, Unit.Gram,
            Allergens: new[] { "none" }, ContainsGmo: false,
            ProteinPer100: 20m, FatPer100: 15m, CarbsPer100: 0m, KcalPer100: 215m);

        var result = await sut.Ingredients.Create(req, default);

        Assert.Equal(201, result.Status());
        var dto = result.Get<IngredientDto>();
        Assert.Equal("Свинина", dto.Name);
        Assert.Equal(IngredientKind.Raw, dto.Kind);
        Assert.Equal(20m, dto.ProteinPer100);
        Assert.Equal(1, dto.Version);
    }

    [Fact]
    public async Task Ingredient_Search_ByQuery_FindsContaining()
    {
        using var sut = new ChefSut();
        // В сидах: Говядина, Лук.
        var result = await sut.Ingredients.Search("гов", default);

        Assert.Equal(200, result.Status());
        var list = result.Get<IReadOnlyList<IngredientDto>>();
        var item = Assert.Single(list);
        Assert.Equal("Говядина", item.Name);
    }

    [Fact]
    public async Task Ingredient_Search_EmptyQuery_ReturnsAll()
    {
        using var sut = new ChefSut();
        var result = await sut.Ingredients.Search(null, default);

        Assert.Equal(200, result.Status());
        var list = result.Get<IReadOnlyList<IngredientDto>>();
        Assert.True(list.Count >= 2);   // Говядина + Лук (+ возможно из общих сидов)
    }

    [Fact]
    public async Task Ingredient_Create_EmptyName_Returns400()
    {
        using var sut = new ChefSut();
        var req = new CreateIngredientRequest(Guid.NewGuid(), "  ", IngredientKind.Raw, Unit.Gram,
            Allergens: Array.Empty<string>(), ContainsGmo: false, null, null, null, null);

        var result = await sut.Ingredients.Create(req, default);

        Assert.Equal(400, result.Status());
    }

    // ----------------- ModifierGroups -----------------

    [Fact]
    public async Task ModifierGroup_Create_WithOptions_Returns201()
    {
        using var sut = new ChefSut();
        var req = new CreateModifierGroupRequest(
            Guid.NewGuid(), "Соус", MinSelect: 0, MaxSelect: 2,
            Options: new[]
            {
                new CreateModifierOptionInput("Барбекю", 30m, Array.Empty<string>()),
                new CreateModifierOptionInput("Чесночный", 25m, Array.Empty<string>()),
            });

        var result = await sut.ModifierGroups.Create(req, default);

        Assert.Equal(201, result.Status());
        var dto = result.Get<ModifierGroupDto>();
        Assert.Equal("Соус", dto.Name);
        Assert.Equal(2, dto.Options.Count);
        Assert.Contains(dto.Options, o => o.Name == "Барбекю" && o.PriceDelta == 30m);
    }

    [Fact]
    public async Task ModifierGroup_Create_MinGtMax_Returns400()
    {
        using var sut = new ChefSut();
        var req = new CreateModifierGroupRequest(Guid.NewGuid(), "X", MinSelect: 3, MaxSelect: 1, Options: null);

        var result = await sut.ModifierGroups.Create(req, default);

        Assert.Equal(400, result.Status());
    }

    [Fact]
    public async Task ModifierGroup_AddOption_ToExisting_Appends()
    {
        using var sut = new ChefSut();
        // ModifierGroup1 в сидах с 2 опциями.
        var req = new CreateModifierOptionRequest(Guid.NewGuid(), "Rare", 0m, Array.Empty<string>());

        var result = await sut.ModifierGroups.AddOption(ChefTestIds.ModifierGroup1, req, default);

        Assert.Equal(200, result.Status());
        var dto = result.Get<ModifierGroupDto>();
        Assert.Equal(3, dto.Options.Count);
        Assert.Contains(dto.Options, o => o.Name == "Rare");
    }

    [Fact]
    public async Task ModifierGroup_AddOption_UnknownGroup_Returns404()
    {
        using var sut = new ChefSut();
        var req = new CreateModifierOptionRequest(Guid.NewGuid(), "X", 0m, Array.Empty<string>());

        var result = await sut.ModifierGroups.AddOption(Guid.NewGuid(), req, default);

        Assert.Equal(404, result.Status());
    }

    [Fact]
    public async Task ModifierGroup_Search_FindsContaining()
    {
        using var sut = new ChefSut();
        // В сидах: «Степень прожарки».
        var result = await sut.ModifierGroups.Search("прожар", default);

        Assert.Equal(200, result.Status());
        var list = result.Get<IReadOnlyList<ModifierGroupDto>>();
        var item = Assert.Single(list);
        Assert.Equal("Степень прожарки", item.Name);
        Assert.Equal(2, item.Options.Count);   // Medium + Well-done из сида
    }

    // ---------- helpers ----------

    private static CreateDishRequest NewDishRequest(string code, string name) => new(
        OperationId: Guid.NewGuid(),
        Code: code,
        Name: name,
        NameEn: null,
        Description: "Описание",
        ItemType: MenuItemType.Dish,
        Category: "mains",
        Station: Station.Kitchen,
        BasePrice: 1250m,
        VatRate: VatRate.TwentyTwo,
        PaymentSubject: PaymentSubject.Commodity,
        AgeRestriction: 0,
        AbvPercent: null,
        CookTimeMin: 15,
        Allergens: new[] { "gluten" },
        MayContain: Array.Empty<string>(),
        Additives: Array.Empty<string>(),
        Tags: new[] { "spicy" },
        ContainsGmo: false,
        IsChildrenMenu: false,
        CanDeliver: true,
        ModifierGroupIds: Array.Empty<Guid>(),
        RecipeLines: null);
}