using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Domain;
using Restaurant.Mobile.ShefApp.Services;

namespace Restaurant.Mobile.ShefApp.ViewModels;

public sealed partial class AddIngredientViewModel : ObservableObject
{
    private readonly IIngredientApi _api;
    private readonly IDialogService _dialogs;

    public IReadOnlyList<EnumOption<IngredientKind>> Kinds { get; } = new[]
    {
        new EnumOption<IngredientKind>(IngredientKind.Raw, "Сырьё"),
        new EnumOption<IngredientKind>(IngredientKind.SemiFinished, "Полуфабрикат"),
    };
    public IReadOnlyList<EnumOption<Unit>> Units { get; } = new[]
    {
        new EnumOption<Unit>(Unit.Gram, "грамм"),
        new EnumOption<Unit>(Unit.Milliliter, "мл"),
    };

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial EnumOption<IngredientKind>? SelectedKind { get; set; }
    [ObservableProperty] public partial EnumOption<Unit>? SelectedUnit { get; set; }
    [ObservableProperty] public partial string AllergensText { get; set; } = "";
    [ObservableProperty] public partial bool ContainsGmo { get; set; }
    [ObservableProperty] public partial string? ProteinText { get; set; }
    [ObservableProperty] public partial string? FatText { get; set; }
    [ObservableProperty] public partial string? CarbsText { get; set; }
    [ObservableProperty] public partial string? KcalText { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public AddIngredientViewModel(IIngredientApi api, IDialogService dialogs)
    {
        _api = api;
        _dialogs = dialogs;
        SelectedKind = Kinds[0];
        SelectedUnit = Units[0];
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            SetError("Укажите название ингредиента.");
            return;
        }

        IsBusy = true;
        ErrorMessage = "";
        try
        {
            var req = new CreateIngredientRequest(
                OperationId: Guid.NewGuid(),
                Name: Name.Trim(),
                Kind: SelectedKind?.Value ?? IngredientKind.Raw,
                Unit: SelectedUnit?.Value ?? Unit.Gram,
                Allergens: SplitCsv(AllergensText),
                ContainsGmo: ContainsGmo,
                ProteinPer100: ParseDecimal(ProteinText),
                FatPer100: ParseDecimal(FatText),
                CarbsPer100: ParseDecimal(CarbsText),
                KcalPer100: ParseDecimal(KcalText));

            var resp = await _api.CreateAsync(req, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                SetError(ParseError("Не создано", resp.StatusCode.Value, resp.Error));
                return;
            }
            await _dialogs.AlertAsync("Готово", $"Ингредиент «{resp.Content.Name}» создан.");
            await Shell.Current.GoToAsync("..");   // назад на RecipePage
        }
        catch (Exception ex)
        {
            SetError("Создание: " + ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task CancelAsync() => Shell.Current.GoToAsync("..");

    private static IReadOnlyList<string> SplitCsv(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        return text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }
    private static decimal? ParseDecimal(string? text)
        => decimal.TryParse((text ?? "").Trim(), out var v) ? v : null;

    private static string ParseError(string prefix, System.Net.HttpStatusCode code, Exception? error)
    {
        var tail = error is Refit.ApiException ae && !string.IsNullOrWhiteSpace(ae.Content)
            ? ae.Content : $"HTTP {(int)code}";
        return $"{prefix}: {tail}";
    }

    private void SetError(string msg)
    {
        ErrorMessage = msg;
        OnPropertyChanged(nameof(HasError));
    }
}