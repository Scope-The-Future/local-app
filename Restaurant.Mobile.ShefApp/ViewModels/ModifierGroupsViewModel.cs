using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Mobile.ShefApp.Models;
using Restaurant.Mobile.ShefApp.Services;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.ShefApp.ViewModels;

public sealed partial class ModifierGroupsViewModel : ObservableObject
{
    private readonly IDishEditorService _editor;
    private readonly IModifierGroupApi _api;
    private readonly IDialogService _dialogs;

    public IDishEditorService Editor => _editor;

    /// <summary>Результаты поиска (с галочками).</summary>
    public ObservableCollection<ModifierGroupPick> Found { get; } = new();

    [ObservableProperty] public partial string SearchText { get; set; } = "";
    [ObservableProperty] public partial bool IsSearching { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public ModifierGroupsViewModel(IDishEditorService editor, IModifierGroupApi api, IDialogService dialogs)
    {
        _editor = editor;
        _api = api;
        _dialogs = dialogs;
        _ = SearchAsync();
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        IsSearching = true;
        ErrorMessage = "";
        try
        {
            var resp = await _api.SearchAsync(string.IsNullOrWhiteSpace(SearchText) ? null : SearchText, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                SetError($"Поиск не удался (HTTP {(int)resp.StatusCode}).");
                return;
            }
            Found.Clear();
            foreach (var dto in resp.Content)
            {
                // Если уже выбран в черновике — галочка стоит.
                var already = _editor.ModifierGroups.FirstOrDefault(g => g.ModifierGroupId == dto.ModifierGroupId);
                Found.Add(new ModifierGroupPick(dto, isSelected: already?.IsSelected ?? false));
            }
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

    /// <summary>Тоггл галочки группы: добавить/убрать из черновика блюда.</summary>
    [RelayCommand]
    private void ToggleGroup(ModifierGroupPick? pick)
    {
        if (pick is null) return;
        pick.IsSelected = !pick.IsSelected;

        // Синхронизируем с черновиком: если выбран — добавим (если ещё нет); если снят — уберём.
        var existing = _editor.ModifierGroups.FirstOrDefault(g => g.ModifierGroupId == pick.ModifierGroupId);
        if (pick.IsSelected && existing is null)
            _editor.ModifierGroups.Add(pick);
        else if (!pick.IsSelected && existing is not null)
            _editor.ModifierGroups.Remove(existing);
    }

    /// <summary>Перейти к созданию новой группы модификаторов.</summary>
    [RelayCommand]
    private Task AddGroupAsync() => Shell.Current.GoToAsync("addmodifiergroup");

    /// <summary>При возврате с AddModifierGroupPage — освежить поиск (новая группа появится в списке).</summary>
    public void OnPageAppearing() => _ = SearchAsync();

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