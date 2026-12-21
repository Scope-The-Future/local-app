using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Mobile.ShefApp.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace Restaurant.Mobile.ShefApp.Services;

public sealed partial class StopListService : ObservableObject, IStopListService
{
    private readonly IStopListApi _stopApi;
    private readonly IChefMenuApi _menuApi;

    public ObservableCollection<StopListRow> Rows { get; } = new();

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public StopListService(IStopListApi stopApi, IChefMenuApi menuApi)
    {
        _stopApi = stopApi;
        _menuApi = menuApi;
        _ = RefreshAsync();
    }

    // загрузка

    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            // Параллельно: все блюда + текущий стоп-лист. Оба запроса независимы.
            var dishesTask = _menuApi.ListDishesAsync(null, CancellationToken.None);
            var stopTask = _stopApi.ListAsync(CancellationToken.None);
            await Task.WhenAll(dishesTask, stopTask);

            var dishesResp = dishesTask.Result;
            var stopResp = stopTask.Result;
            if (!dishesResp.IsSuccessStatusCode || dishesResp.Content is null)
            {
                OnUi(() => SetError($"Блюда не загружены (HTTP {(int)dishesResp.StatusCode})."));
                return;
            }
            // Стоп-лист мог не загрузиться — не fatally: покажем все блюда как «Доступно».
            var stopMap = (stopResp.IsSuccessStatusCode && stopResp.Content is not null)
                ? stopResp.Content.ToDictionary(s => s.MenuItemId, s => s.Reason)
                : new Dictionary<Guid, string?>();

            var rows = dishesResp.Content
                .OrderBy(d => d.Category).ThenBy(d => d.Name)
                .Select(d => new StopListRow(
                    d.DishId, d.Name, d.Code, d.Category,
                    isStopped: stopMap.ContainsKey(d.DishId),
                    reason: stopMap.GetValueOrDefault(d.DishId)))
                .ToList();

            OnUi(() =>
            {
                Rows.Clear();
                foreach (var r in rows) Rows.Add(r);
            });
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Загрузка: " + ex.Message));
        }
        finally
        {
            OnUi(() => IsBusy = false);
        }
    }

    // действия

    public async Task<bool> ToggleAsync(Guid dishId, string? reason = null)
    {
        var row = Rows.FirstOrDefault(r => r.DishId == dishId);
        if (row is null) return false;

        try
        {
            if (row.IsStopped)
            {
                // Убрать из стопа.
                var resp = await _stopApi.RemoveAsync(dishId, CancellationToken.None);
                if (!resp.IsSuccessStatusCode)
                {
                    OnUi(() => SetError(ParseError("Не удалось вернуть блюдо", resp.StatusCode.Value, resp.Error)));
                    return false;
                }
                OnUi(() => { row.IsStopped = false; row.Reason = null; });
            }
            else
            {
                // Поставить в стоп (с причиной).
                var req = new AddToStopListRequest(dishId, reason);
                var resp = await _stopApi.AddAsync(req, CancellationToken.None);
                if (!resp.IsSuccessStatusCode)
                {
                    OnUi(() => SetError(ParseError("Не удалось поставить в стоп", resp.StatusCode.Value, resp.Error)));
                    return false;
                }
                OnUi(() => { row.IsStopped = true; row.Reason = reason; });
            }
            return true;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Стоп-лист: " + ex.Message));
            return false;
        }
    }

    // хелперы
    private static string ParseError(string prefix, System.Net.HttpStatusCode code, Exception? error)
    {
        var tail = error is Refit.ApiException ae && !string.IsNullOrWhiteSpace(ae.Content)
            ? ae.Content
            : $"HTTP {(int)code}";
        return $"{prefix}: {tail}";
    }

    private void SetError(string msg)
    {
        ErrorMessage = msg;
        OnPropertyChanged(nameof(HasError));
        Device.StartTimer(TimeSpan.FromSeconds(5), () =>
        {
            ErrorMessage = string.Empty;
            OnPropertyChanged(nameof(HasError));
            return false;
        });
    }

    private static void OnUi(Action a) => MainThread.BeginInvokeOnMainThread(a);
}