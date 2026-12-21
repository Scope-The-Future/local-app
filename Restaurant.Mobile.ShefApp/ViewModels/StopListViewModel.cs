using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Mobile.ShefApp.Models;
using Restaurant.Mobile.ShefApp.Services;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.ShefApp.ViewModels;

public sealed partial class StopListViewModel : ObservableObject
{
    private readonly IStopListService _stop;
    private readonly IDialogService _dialogs;

    public IStopListService Stop => _stop;

    /// <summary>Отфильтрованный по поиску список (View привязывается сюда; пересобирается при поиске).</summary>
    public ObservableCollection<StopListRow> Filtered { get; } = new();

    [ObservableProperty] public partial string SearchText { get; set; } = "";

    public StopListViewModel(IStopListService stop, IDialogService dialogs)
    {
        _stop = stop;
        _dialogs = dialogs;
        _stop.Rows.CollectionChanged += (_, _) => RebuildFiltered();
        RebuildFiltered();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await _stop.RefreshAsync();

    /// <summary>Тап по бейджу/кнопке «В стоп»/«Вернуть»: toggle состояния блюда.</summary>
    [RelayCommand]
    private async Task ToggleAsync(StopListRow? row)
    {
        if (row is null) return;

        if (!row.IsStopped)
        {
            // Постановка в стоп — спросим причину (опционально, можно пусто).
            var reason = await _dialogs.PromptAsync("Стоп-лист", "Причина (необязательно)",
                placeholder: "напр. нет продукта", initialValue: "");
            if (reason is null) return;   // отмена prompt = отмена действия
            var ok = await _stop.ToggleAsync(row.DishId, string.IsNullOrWhiteSpace(reason) ? null : reason);
            if (ok) await _dialogs.AlertAsync("Готово", $"{row.Name} — в стопе");
        }
        else
        {
            // Возврат из стопа — без подтверждения (частое быстрое действие).
            var ok = await _stop.ToggleAsync(row.DishId);
            if (ok) await _dialogs.AlertAsync("Готово", $"{row.Name} — доступен");
        }
    }

    /// <summary>Пересобрать Filtered по SearchText (вызывается при изменении текста).</summary>
    partial void OnSearchTextChanged(string value) => RebuildFiltered();

    private void RebuildFiltered()
    {
        var q = (SearchText ?? "").Trim().ToLowerInvariant();
        var rows = _stop.Rows.AsEnumerable();
        if (!string.IsNullOrEmpty(q))
            rows = rows.Where(r => r.Name.ToLowerInvariant().Contains(q)
                                || r.Code.ToLowerInvariant().Contains(q));

        var ordered = rows.OrderBy(r => r.Category).ThenBy(r => r.Name).ToList();
        MainThread.BeginInvokeOnMainThread(() =>
        {
            Filtered.Clear();
            foreach (var r in ordered) Filtered.Add(r);
        });
    }
}