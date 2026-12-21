using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Mobile.ShefApp.Models;
using Restaurant.Mobile.ShefApp.Services;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.ShefApp.ViewModels;

public sealed partial class RecipeViewModel : ObservableObject
{
    private readonly IDishEditorService _editor;
    private readonly IIngredientApi _ingredients;

    public IDishEditorService Editor => _editor;

    /// <summary>Результаты поиска (для добавления в техкарту).</summary>
    public ObservableCollection<IngredientPick> Found { get; } = new();

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial bool IsSearching { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public RecipeViewModel(IDishEditorService editor, IIngredientApi ingredients)
    {
        _editor = editor;
        _ingredients = ingredients;
        MarkFoundAlreadyAdded();
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        IsSearching = true;
        ErrorMessage = "";
        try
        {
            var resp = await _ingredients.SearchAsync(string.IsNullOrWhiteSpace(SearchText) ? null : SearchText, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                SetError($"Поиск не удался (HTTP {(int)resp.StatusCode}).");
                return;
            }
            Found.Clear();
            foreach (var dto in resp.Content)
                Found.Add(new IngredientPick(dto, IsAddedAlready(dto.IngredientId)));
        }
        catch (Exception ex)
        {
            SetError("Поиск: " + ex.Message);
        }
        finally
        {
            IsSearching = false;
        }
    }

    /// <summary>Добавить ингредиент в техкарту (новая строка с gross/net=0 — шеф впишет значения).</summary>
    [RelayCommand]
    private void AddToRecipe(IngredientPick? pick)
    {
        if (pick is null || pick.IsAdded) return;
        var line = new DraftRecipeLine(pick.IngredientId, pick.Name, pick.Source.Unit.ToString());
        _editor.RecipeLines.Add(line);
        pick.IsAdded = true;
    }

    /// <summary>Удалить строку техкарты.</summary>
    [RelayCommand]
    private void RemoveLine(DraftRecipeLine? line)
    {
        if (line is null) return;
        _editor.RecipeLines.Remove(line);
        // Освободим галочку в Found (если ещё показан).
        var pick = Found.FirstOrDefault(p => p.IngredientId == line.IngredientId);
        if (pick is not null) pick.IsAdded = false;
    }

    /// <summary>Перейти к созданию нового ингредиента.</summary>
    [RelayCommand]
    private Task AddIngredientAsync() => Shell.Current.GoToAsync("addingredient");

    /// <summary>При возврате с AddIngredientPage — освежить галочки и (если был поиск) результаты.</summary>
    public void OnPageAppearing()
    {
        MarkFoundAlreadyAdded();
    }

    // хелперы

    private bool IsAddedAlready(Guid ingredientId)
        => _editor.RecipeLines.Any(r => r.IngredientId == ingredientId);

    private void MarkFoundAlreadyAdded()
    {
        foreach (var p in Found) p.IsAdded = IsAddedAlready(p.IngredientId);
    }

    private void SetError(string msg)
    {
        ErrorMessage = msg;
        OnPropertyChanged(nameof(HasError));
        Device.StartTimer(TimeSpan.FromSeconds(5), () =>
        {
            ErrorMessage = "";
            OnPropertyChanged(nameof(HasError));
            return false;
        });
    }
}