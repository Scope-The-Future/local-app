using CommunityToolkit.Mvvm.ComponentModel;
using Refit;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Domain;
using Restaurant.Mobile.ShefApp.Models;
using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Mobile.ShefApp.Services;

public sealed partial class DishEditorService : ObservableObject, IDishEditorService
{
    private readonly IChefMenuApi _menuApi;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // поля основной формы
    [ObservableProperty] public partial string Code { get; set; } = "";
    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string? NameEn { get; set; }
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial MenuItemType ItemType { get; set; } = MenuItemType.Dish;
    [ObservableProperty] public partial string Category { get; set; } = "";
    [ObservableProperty] public partial Station Station { get; set; } = Station.Kitchen;
    [ObservableProperty] public partial decimal BasePrice { get; set; }
    [ObservableProperty] public partial VatRate VatRate { get; set; } = VatRate.None;
    [ObservableProperty] public partial PaymentSubject PaymentSubject { get; set; } = PaymentSubject.Commodity;
    [ObservableProperty] public partial int AgeRestriction { get; set; }
    [ObservableProperty] public partial decimal? AbvPercent { get; set; }
    [ObservableProperty] public partial int? CookTimeMin { get; set; }
    [ObservableProperty] public partial string AllergensText { get; set; } = "";
    [ObservableProperty] public partial string TagsText { get; set; } = "";
    [ObservableProperty] public partial bool ContainsGmo { get; set; }
    [ObservableProperty] public partial bool IsChildrenMenu { get; set; }
    [ObservableProperty] public partial bool CanDeliver { get; set; } = true;

    // фото
    [ObservableProperty] public partial byte[]? ImageBytes { get; set; }
    [ObservableProperty] public partial string? ImageContentType { get; set; }

    // техкарта / группы
    public ObservableCollection<DraftRecipeLine> RecipeLines { get; } = new();
    public ObservableCollection<ModifierGroupPick> ModifierGroups { get; } = new();

    public IReadOnlyList<Guid> SelectedModifierGroupIds =>
        ModifierGroups.Where(g => g.IsSelected).Select(g => g.ModifierGroupId).ToList();

    [ObservableProperty] public partial bool IsBusy { get; set; }

    public DishEditorService(IChefMenuApi menuApi) => _menuApi = menuApi;

    // submit

    public async Task<(DishFullDto? Dish, string? Error)> CreateAsync()
    {
        IsBusy = true;
        try
        {
            var req = BuildRequest();
            var dishJson = JsonSerializer.Serialize(req, JsonOpts);
            var dishStream = new StreamPart(
                new MemoryStream(Encoding.UTF8.GetBytes(dishJson)),
                "dish.json", "application/json");

            // Фото — опционально. Refit требует непустой StreamPart, поэтому для «без фото» шлём пустой
            // стрим: сервер (MenuController.CreateDish) проверяет длину части «image» и игнорирует пустую.
            StreamPart imageStream;
            if (ImageBytes is { Length: > 0 } bytes)
                imageStream = new StreamPart(new MemoryStream(bytes), "image.jpg", ImageContentType ?? "image/jpeg");
            else
                imageStream = new StreamPart(new MemoryStream(), "image.jpg", "application/octet-stream");

            var resp = await _menuApi.CreateDishAsync(dishStream, imageStream, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
                return (null, ParseError("Блюдо не создано", resp.StatusCode.Value, resp.Error));
            return (resp.Content, null);
        }
        catch (Exception ex)
        {
            return (null, "Создание блюда: " + ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // сброс

    public void Reset()
    {
        Code = "";
        Name = "";
        NameEn = null;
        Description = null;
        ItemType = MenuItemType.Dish;
        Category = "";
        Station = Station.Kitchen;
        BasePrice = 0;
        VatRate = VatRate.None;
        PaymentSubject = PaymentSubject.Commodity;
        AgeRestriction = 0;
        AbvPercent = null;
        CookTimeMin = null;
        AllergensText = "";
        TagsText = "";
        ContainsGmo = false;
        IsChildrenMenu = false;
        CanDeliver = true;
        ImageBytes = null;
        ImageContentType = null;
        RecipeLines.Clear();
        ModifierGroups.Clear();
    }

    // хелперы

    private CreateDishRequest BuildRequest()
    {
        var recipeLines = RecipeLines
            .Where(r => r.GrossText > 0)
            .Select(r => new RecipeLineInput(r.IngredientId, r.GrossText, r.NetText, Unit.Gram))
            .ToList();
        return new CreateDishRequest(
            OperationId: Guid.NewGuid(),
            Code: Code.Trim(),
            Name: Name.Trim(),
            NameEn: string.IsNullOrWhiteSpace(NameEn) ? null : NameEn.Trim(),
            Description: string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            ItemType: ItemType,
            Category: string.IsNullOrWhiteSpace(Category) ? "mains" : Category.Trim(),
            Station: Station,
            BasePrice: BasePrice,
            VatRate: VatRate,
            PaymentSubject: PaymentSubject,
            AgeRestriction: AgeRestriction,
            AbvPercent: AbvPercent,
            CookTimeMin: CookTimeMin,
            Allergens: SplitCsv(AllergensText),
            MayContain: Array.Empty<string>(),
            Additives: Array.Empty<string>(),
            Tags: SplitCsv(TagsText),
            ContainsGmo: ContainsGmo,
            IsChildrenMenu: IsChildrenMenu,
            CanDeliver: CanDeliver,
            ModifierGroupIds: SelectedModifierGroupIds,
            RecipeLines: recipeLines.Count > 0 ? recipeLines : null);
    }

    private static IReadOnlyList<string> SplitCsv(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        return text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();
    }

    private static string ParseError(string prefix, System.Net.HttpStatusCode code, Exception? error)
    {
        var tail = error is Refit.ApiException ae && !string.IsNullOrWhiteSpace(ae.Content)
            ? ae.Content
            : $"HTTP {(int)code}";
        return $"{prefix}: {tail}";
    }
}