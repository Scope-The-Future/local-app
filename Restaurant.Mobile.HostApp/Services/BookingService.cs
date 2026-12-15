using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Contracts.Bookings.Refit;
using Restaurant.Domain;
using Restaurant.Mobile.HostApp.Models;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.HostApp.Services;

public sealed partial class BookingService : ObservableObject, IBookingService
{
    private readonly IBookingApi _api;

    private const int WalkInDurationMinutes = 90;

    public ObservableCollection<TableRow> Tables { get; } = new();

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public BookingService(IBookingApi api)
    {
        _api = api;
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var resp = await _api.ListTablesAsync(null, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                OnUi(() => SetError($"Загрузка не удалась (HTTP {(int)resp.StatusCode})."));
                return;
            }
            var rows = resp.Content
                .Select(t => new TableRow(t.TableNumber, t.Capacity, t.Occupancy,
                    t.ActiveReservation?.GuestName, t.ActiveReservation?.EndsAt, t.ActiveReservation?.ReservationId))
                .OrderBy(r => r.TableNumber)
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
                OnUi(() => SetError(ParseError("Бронь не создана", resp.StatusCode!.Value, resp.Error)));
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
            // +1с — пройти серверную проверку StartsAt >= now (гонка часов клиент/сервер).
            var req = new CreateReservationRequest(opId, nowUtc.AddSeconds(1),
                WalkInDurationMinutes, GuestName: "Очный приход");
            var resp = await _api.ReserveAsync(tableNumber, req, CancellationToken.None);
            if (!resp.IsSuccessStatusCode || resp.Content is null)
            {
                OnUi(() => SetError(ParseError("Не удалось занять стол", resp.StatusCode!.Value, resp.Error)));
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
                OnUi(() => SetError(ParseError("Отмена не удалась", resp.StatusCode!.Value, resp.Error)));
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
                OnUi(() => SetError(ParseError(label + " не удалось", resp.StatusCode!.Value, resp.Error)));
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

    public async Task<TableStateDto?> GetStateAsync(string tableNumber)
    {
        try
        {
            var resp = await _api.GetTableStateAsync(tableNumber, null, CancellationToken.None);
            if (resp.IsSuccessStatusCode) return resp.Content;
            OnUi(() => SetError($"Состояние стола (HTTP {resp.StatusCode})."));
            return null;
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Состояние: " + ex.Message));
            return null;
        }
    }

    public async Task<IReadOnlyList<ReservationRow>> ListReservationsAsync(string tableNumber)
    {
        try
        {
            var resp = await _api.ListReservationsAsync(tableNumber, null, null, CancellationToken.None);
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