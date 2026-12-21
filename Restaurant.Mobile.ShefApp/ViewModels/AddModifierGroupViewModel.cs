using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Mobile.ShefApp.Services;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.ShefApp.ViewModels;

public sealed partial class AddModifierGroupViewModel : ObservableObject
{
    private readonly IModifierGroupApi _api;
    private readonly IDialogService _dialogs;

    /// <summary>Опция в форме (локально, до отправки). PriceDeltaText — строка для Entry.</summary>
    public sealed partial class DraftOption : ObservableObject
    {
        [ObservableProperty] public partial string Name { get; set; } = "";
        [ObservableProperty] public partial string PriceDeltaText { get; set; } = "0";

        public DraftOption(string name = "", string price = "0") { Name = name; PriceDeltaText = price; }
    }

    public ObservableCollection<DraftOption> Options { get; } = new();

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string MinText { get; set; } = "0";
    [ObservableProperty] public partial string MaxText { get; set; } = "1";
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public AddModifierGroupViewModel(IModifierGroupApi api, IDialogService dialogs)
    {
        _api = api;
        _dialogs = dialogs;
        Options.Add(new DraftOption());   // одна пустая строка для начала
    }

    [RelayCommand]
    private void AddOption() => Options.Add(new DraftOption());

    [RelayCommand]
    private void RemoveOption(DraftOption? opt)
    {
        if (opt is not null) Options.Remove(opt);
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        // Валидация.
        if (string.IsNullOrWhiteSpace(Name))
        {
            SetError("Укажите название группы.");
            return;
        }
        if (!int.TryParse(MinText, out var min) || min < 0)
        {
            SetError("Мин. выбор — целое ≥ 0.");
            return;
        }
        if (!int.TryParse(MaxText, out var max) || max < 1)
        {
            SetError("Макс. выбор — целое ≥ 1.");
            return;
        }
        if (min > max)
        {
            SetError("Мин. выбор не может быть больше макс.");
            return;
        }

        var opts = Options
            .Where(o => !string.IsNullOrWhiteSpace(o.Name))
            .Select(o => new CreateModifierOptionInput(
                o.Name.Trim(),
                decimal.TryParse(o.PriceDeltaText, out var d) ? d : 0m,
                Array.Empty<string>()))
            .ToList();

        IsBusy = true;
        ErrorMessage = "";
        try
        {
            var req = new CreateModifierGroupRequest(
                OperationId: Guid.NewGuid(), Name: Name.Trim(),
                MinSelect: min, MaxSelect: max, Options: opts);

            var resp = await _api.CreateAsync(req, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                SetError(ParseError("Не создано", resp.StatusCode.Value, resp.Error));
                return;
            }
            await _dialogs.AlertAsync("Готово", $"Группа «{resp.Content.Name}» создана.");
            await Shell.Current.GoToAsync("..");   // назад на ModifierGroupsPage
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