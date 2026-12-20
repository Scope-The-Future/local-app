using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.AspNetCore.SignalR.Client;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Contracts.Bookings.Refit;
using Restaurant.Domain;
using Restaurant.Mobile.HostApp.Models;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.HostApp.Services;

public sealed partial class BookingService : ObservableObject, IBookingService
{
    private readonly IBookingApi _api;
    private readonly IBookingHubService _hub;

    // Очный приход: оценка длительности визита (1.5ч — в пределах [1ч, 4ч]). Гость уходит раньше →
    // хост жмёт «Освободить» (Completed); окно брони обрезается фактом завершения, а не длительностью.
    private const int WalkInDurationMinutes = 90;

    // Debounce полного рефреша по шторму хаб-событий: если за 400мс пришло несколько пушей,
    // выполнится один GET /api/tables (а не по числу событий). Инкрементный патч идёт без задержки.
    private const int HubRefreshDebounceMs = 400;

    public ObservableCollection<TableRow> Tables { get; } = new();

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    [ObservableProperty] public partial string ConnectionStateText { get; set; } = "Нет связи";
    [ObservableProperty] public partial bool IsConnected { get; set; }
    [ObservableProperty] public partial Color ConnectionColor { get; set; } = Color.FromArgb("#9CA3AF");

    public BookingService(IBookingApi api, IBookingHubService hub)
    {
        _api = api;
        _hub = hub;

        // Подписка на хаб-события: инкрементный патч доски + debounce-рефреш как страховка.
        _hub.TableStatusChanged += (_, e) => OnHubTableChanged(e.TableNumber, e.Table);
        _hub.TableCreated += (_, e) => OnHubTableChanged(e.TableNumber, e.Table);
        _hub.TableCapacityChanged += (_, e) => OnHubTableChanged(e.TableNumber, e.Table);
        _hub.TableDeleted += (_, e) => OnHubTableDeleted(e.TableNumber);
        _hub.ConnectionChanged += (_, state) => OnHubConnectionChanged(state);

        _ = RefreshAsync();
        _ = _hub.StartAsync(CancellationToken.None);
    }

    private void OnHubTableChanged(string tableNumber, TableOverviewDto dto)
    {
        // Пришло новое состояние стола — найдём строку и обновим in-place; если нет — добавим.
        OnUi(() =>
        {
            var row = Tables.FirstOrDefault(t => t.TableNumber == tableNumber);
            if (row is null)
            {
                Tables.Add(ToRow(dto));
                SortTables();
            }
            else
            {
                row.Occupancy = dto.Occupancy;
                row.ActiveGuest = dto.ActiveReservation?.GuestName;
                row.ActiveUntilUtc = dto.ActiveReservation?.EndsAt;
                row.ActiveReservationId = dto.ActiveReservation?.ReservationId;
            }
        });
        ScheduleHubRefresh();
    }

    private void OnHubTableDeleted(string tableNumber)
    {
        OnUi(() =>
        {
            var row = Tables.FirstOrDefault(t => t.TableNumber == tableNumber);
            if (row is not null) Tables.Remove(row);
        });
    }

    private void OnHubConnectionChanged(HubConnectionState state)
    {
        OnUi(() =>
        {
            (ConnectionStateText, IsConnected, ConnectionColor) = state switch
            {
                HubConnectionState.Connected => ("На связи", true, Color.FromArgb("#22C55E")),
                HubConnectionState.Connecting => ("Подключение…", false, Color.FromArgb("#F59E0B")),
                HubConnectionState.Reconnecting => ("Переподключение…", false, Color.FromArgb("#F59E0B")),
                _ => ("Нет связи", false, Color.FromArgb("#9CA3AF")),
            };
            if (state == HubConnectionState.Connected)
                _ = RefreshAsync();
        });
    }

    private CancellationTokenSource? _refreshCts;
    private void ScheduleHubRefresh()
    {
        OnUi(() =>
        {
            _refreshCts?.Cancel();
            _refreshCts = new CancellationTokenSource();
            var token = _refreshCts.Token;
            Device.StartTimer(TimeSpan.FromMilliseconds(HubRefreshDebounceMs), () =>
            {
                if (!token.IsCancellationRequested) _ = RefreshAsync();
                return false; // одноразовый
            });
        });
    }

    public async Task StartHubAsync()
    {
        try { await _hub.StartAsync(CancellationToken.None); }
        catch (Exception ex)
        {
            OnUi(() => SetError("Хаб столов: " + ex.Message));
            // Не фатально — REST работает; доска обновляется вручную и после действий.
        }
    }

    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var resp = await _api.ListTablesAsync(null, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                OnUi(() => SetError($"Загрузка не удалась (HTTP {resp.StatusCode})."));
                return;
            }
            var rows = resp.Content
                .Select(ToRow)
                .OrderBy(r => r.TableNumber, StringComparer.OrdinalIgnoreCase)
                .ToList();
            OnUi(() =>
            {
                Tables.Clear();
                foreach (var r in rows) Tables.Add(r);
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

    private static TableRow ToRow(TableOverviewDto t) =>
        new(t.TableNumber, t.Capacity, t.Occupancy,
            t.ActiveReservation?.GuestName, t.ActiveReservation?.EndsAt, t.ActiveReservation?.ReservationId);

    private void SortTables()
    {
        // Сортировка ObservableCollection in-place по номеру (для добавленных через хаб).
        var sorted = Tables.OrderBy(t => t.TableNumber, StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            var idx = Tables.IndexOf(sorted[i]);
            if (idx != i) Tables.Move(idx, i);
        }
    }

    public async Task<bool> ReserveAsync(string tableNumber, DateTime startsAtUtc, int durationMinutes,
        string? guestName, int? guestCount, string? phone, string? notes)
    {
        try
        {
            // OperationId — новый на каждую попытку (повтор кнопки = новая бронь, как и задумано).
            var req = new CreateReservationRequest(Guid.NewGuid(), startsAtUtc, durationMinutes,
                guestName, guestCount, phone, notes);
            var resp = await _api.ReserveAsync(tableNumber, req, CancellationToken.None);
            if (!resp.IsSuccessStatusCode)
            {
                OnUi(() => SetError(ParseError("Бронь не создана", resp.StatusCode.Value, resp.Error)));
                return false;
            }
            await RefreshAsync();
            return true;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Бронь: " + ex.Message));
            return false;
        }
    }

    public async Task<bool> SeatWalkInAsync(string tableNumber)
    {
        try
        {
            var nowUtc = DateTime.UtcNow;
            var opId = Guid.NewGuid();
            var req = new CreateReservationRequest(opId, nowUtc.AddSeconds(1),
                WalkInDurationMinutes, GuestName: "Очный приход");
            var resp = await _api.ReserveAsync(tableNumber, req, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                OnUi(() => SetError(ParseError("Не удалось занять стол", resp.StatusCode.Value, resp.Error)));
                return false;
            }
            // Сразу Seated — стол физически занят гостем.
            var seat = await _api.SetStatusAsync(resp.Content.ReservationId,
                new SetReservationStatusRequest(ReservationStatus.Seated), CancellationToken.None);
            if (!seat.IsSuccessStatusCode)
            {
                OnUi(() => SetError($"Занять: статус не изменён (HTTP {seat.StatusCode})."));
                return false;
            }
            await RefreshAsync();
            return true;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Занять: " + ex.Message));
            return false;
        }
    }

    public async Task<bool> SeatAsync(Guid reservationId)
        => await TransitionAsync(reservationId, ReservationStatus.Seated, "Гости пришли");

    public async Task<bool> CompleteAsync(Guid reservationId)
        => await TransitionAsync(reservationId, ReservationStatus.Completed, "Завершить визит");

    public async Task<bool> CancelAsync(Guid reservationId, string? reason)
    {
        try
        {
            var resp = await _api.CancelAsync(reservationId, new CancelReservationRequest(reason), CancellationToken.None);
            if (!resp.IsSuccessStatusCode)
            {
                OnUi(() => SetError(ParseError("Отмена не удалась", resp.StatusCode.Value, resp.Error)));
                return false;
            }
            await RefreshAsync();
            return true;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Отмена: " + ex.Message));
            return false;
        }
    }

    private async Task<bool> TransitionAsync(Guid reservationId, ReservationStatus status, string label)
    {
        try
        {
            var resp = await _api.SetStatusAsync(reservationId,
                new SetReservationStatusRequest(status), CancellationToken.None);
            if (!resp.IsSuccessStatusCode)
            {
                OnUi(() => SetError(ParseError(label + " не удалось", resp.StatusCode.Value, resp.Error)));
                return false;
            }
            await RefreshAsync();
            return true;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError($"{label}: {ex.Message}"));
            return false;
        }
    }
    public async Task<TableOverviewDto?> CreateTableAsync(string number, int capacity)
    {
        try
        {
            // OperationId — идемпотентности по Number достаточно (сервер вернёт существующий 200),
            // но OperationId обязателен в контракте — генерируем.
            var req = new CreateTableRequest(Guid.NewGuid(), number, capacity);
            var resp = await _api.CreateTableAsync(req, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                OnUi(() => SetError(ParseError("Стол не создан", resp.StatusCode.Value, resp.Error)));
                return null;
            }
            await RefreshAsync();
            return resp.Content;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Создание стола: " + ex.Message));
            return null;
        }
    }

    public async Task<bool> UpdateCapacityAsync(string tableNumber, int newCapacity)
    {
        try
        {
            var resp = await _api.UpdateTableCapacityAsync(tableNumber,
                new UpdateTableCapacityRequest(newCapacity), CancellationToken.None);
            if (!resp.IsSuccessStatusCode)
            {
                OnUi(() => SetError(ParseError("Вместимость не изменена", resp.StatusCode.Value, resp.Error)));
                return false;
            }
            await RefreshAsync();
            return true;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Вместимость: " + ex.Message));
            return false;
        }
    }

    public async Task<bool> DeleteTableAsync(string tableNumber)
    {
        try
        {
            var resp = await _api.DeleteTableAsync(tableNumber, CancellationToken.None);
            if (!resp.IsSuccessStatusCode)
            {
                OnUi(() => SetError(ParseError("Удаление не удалось", resp.StatusCode.Value, resp.Error)));
                return false;
            }
            await RefreshAsync();
            return true;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Удаление: " + ex.Message));
            return false;
        }
    }
    public async Task<TableStateDto?> GetStateAsync(string tableNumber)
    {
        try
        {
            var resp = await _api.GetTableStateAsync(tableNumber, null, CancellationToken.None);
            if (resp.IsSuccessStatusCode) return resp.Content;
            OnUi(() => SetError($"Состояние стола (HTTP {(int)resp.StatusCode})."));
            return null;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Состояние: " + ex.Message));
            return null;
        }
    }

    public async Task<IReadOnlyList<ReservationRow>> ListReservationsAsync(string tableNumber)
        => await ListReservationsAsync(tableNumber, null, null);

    public async Task<IReadOnlyList<ReservationRow>> ListReservationsAsync(string tableNumber, DateTime? fromUtc, DateTime? toUtc)
    {
        try
        {
            var resp = await _api.ListReservationsAsync(tableNumber, fromUtc, toUtc, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null) return Array.Empty<ReservationRow>();
            return resp.Content
                .Select(r => new ReservationRow(r.ReservationId, r.StartsAt, r.EndsAt, r.DurationMinutes,
                    r.Status, r.GuestName, r.GuestCount, r.Phone))
                .ToList();
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Список броней: " + ex.Message));
            return Array.Empty<ReservationRow>();
        }
    }

    /// <summary>Из тела ошибки API (например, конфликт пересечения окон) достаём сообщение.</summary>
    private static string ParseError(string prefix, System.Net.HttpStatusCode code, Exception? error)
    {
        var tail = error is Refit.ApiException ae && !string.IsNullOrWhiteSpace(ae.Content)
            ? ae.Content
            : $"HTTP {(int)code}";
        // Сервер шлёт {"message": "..."} — вытащим, но без парсинга JSON (надёжно для любого тела).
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