using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Domain;
using Restaurant.Mobile.HostApp.Models;
using Restaurant.Mobile.HostApp.Services;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.HostApp.ViewModels;

public sealed partial class TableDetailViewModel : ObservableObject
{
    private readonly IBookingService _svc;

    public string TableNumber { get; private set; } = "";

    [ObservableProperty] public partial string Title { get; set; } = "Стол";
    [ObservableProperty] public partial string CapacityText { get; set; } = "";
    [ObservableProperty] public partial string OccupancyText { get; set; } = "";
    [ObservableProperty] public partial Color OccupancyColor { get; set; } = Color.FromArgb("#9CA3AF");
    [ObservableProperty] public partial string ActiveSummary { get; set; } = "";
    [ObservableProperty] public partial ObservableCollection<ReservationRow> Reservations { get; set; } = new();
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    // Доступность действий по текущему состоянию (для видимости кнопок в XAML).
    [ObservableProperty] public partial bool CanSeat { get; set; }       // Reserved (Confirmed active)
    [ObservableProperty] public partial bool CanCancel { get; set; }     // Reserved
    [ObservableProperty] public partial bool CanComplete { get; set; }   // Seated
    [ObservableProperty] public partial Guid? ActiveReservationId { get; set; }

    public TableDetailViewModel(IBookingService svc) => _svc = svc;

    public async Task LoadAsync(string tableNumber)
    {
        TableNumber = tableNumber;
        Title = $"Стол {tableNumber}";
        await RefreshStateAsync();
    }

    private async Task RefreshStateAsync()
    {
        IsBusy = true;
        try
        {
            var state = await _svc.GetStateAsync(TableNumber);
            if (state is null)
            {
                SetLocalError("Не удалось загрузить состояние стола.");
                return;
            }

            CapacityText = $"Вместимость: {state.Capacity} чел.";
            _currentCapacity = state.Capacity;
            OccupancyText = state.Occupancy switch
            {
                TableOccupancy.Free => "Свободен",
                TableOccupancy.Reserved => "Зарезервирован",
                TableOccupancy.Seated => "Занят гостями",
                _ => "—",
            };
            OccupancyColor = state.Occupancy switch
            {
                TableOccupancy.Free => Color.FromArgb("#22C55E"),
                TableOccupancy.Reserved => Color.FromArgb("#F59E0B"),
                TableOccupancy.Seated => Color.FromArgb("#EF4444"),
                _ => Color.FromArgb("#9CA3AF"),
            };

            ActiveReservationId = state.ActiveReservation?.ReservationId;
            ActiveSummary = state.ActiveReservation is { } a
                ? $"{(string.IsNullOrWhiteSpace(a.GuestName) ? "Гость" : a.GuestName)} · до {a.EndsAt.ToLocalTime():HH:mm}"
                : (state.NextReservation is { } n
                    ? $"Следующая бронь в {n.StartsAt.ToLocalTime():HH:mm}"
                    : "Нет активной брони");

            CanSeat = state.Occupancy == TableOccupancy.Reserved;
            CanCancel = state.Occupancy == TableOccupancy.Reserved;
            CanComplete = state.Occupancy == TableOccupancy.Seated;

            var list = await _svc.ListReservationsAsync(TableNumber);
            Reservations = new ObservableCollection<ReservationRow>(list);
        }
        catch (Exception ex)
        {
            SetLocalError(ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // --------------------- действия ---------------------

    [RelayCommand]
    private async Task RefreshAsync() => await RefreshStateAsync();

    [RelayCommand]
    private Task ReserveByCallAsync()
        => Shell.Current.GoToAsync($"reserve?tableNumber={Uri.EscapeDataString(TableNumber)}");

    [RelayCommand]
    private async Task SeatWalkInAsync() => await RunActionAsync(() => _svc.SeatWalkInAsync(TableNumber), "Занять");

    [RelayCommand]
    private async Task SeatAsync()
    {
        if (ActiveReservationId is { } id)
            await RunActionAsync(() => _svc.SeatAsync(id), "Гости пришли");
    }

    [RelayCommand]
    private async Task CompleteAsync()
    {
        if (ActiveReservationId is { } id)
            await RunActionAsync(() => _svc.CompleteAsync(id), "Завершить визит");
    }

    [RelayCommand]
    private async Task CancelAsync()
    {
        if (ActiveReservationId is { } id)
            await RunActionAsync(() => _svc.CancelAsync(id, "Отмена на стойке"), "Отмена");
    }

    /// <summary>
    /// Изменить вместимость стола (PATCH /api/tables/{n}/capacity). Диалог ввода новой вместимости;
    /// границы [1, 64]. Сервер вернёт 409, если активная бронь превысит новую — покажем сообщение.
    /// </summary>
    [RelayCommand]
    private async Task UpdateCapacityAsync()
    {
        if (Application.Current?.MainPage is not { } page) return;
        var current = _currentCapacity <= 0 ? 4 : _currentCapacity;
        var input = await page.DisplayPromptAsync(
            "Вместимость", $"Новая вместимость стола {TableNumber} (1–64)", accept: "Сохранить", cancel: "Отмена",
            initialValue: current.ToString(), keyboard: Keyboard.Numeric);
        if (string.IsNullOrWhiteSpace(input)) return;
        if (!int.TryParse(input.Trim(), out var cap) || cap < 1 || cap > 64)
        {
            await page.DisplayAlertAsync("Ошибка", "Вместимость — целое от 1 до 64.", "Понятно");
            return;
        }
        IsBusy = true;
        try
        {
            var ok = await _svc.UpdateCapacityAsync(TableNumber, cap);
            if (!ok)
                SetLocalError(_svc.HasError ? _svc.ErrorMessage : "Не удалось изменить вместимость.");
            else
                ErrorMessage = string.Empty;
            await RefreshStateAsync();
        }
        finally { IsBusy = false; }
    }

    /// <summary>
    /// Удалить стол (DELETE /api/tables/{n}). Подтверждение; сервер вернёт 409 при активных/будущих
    /// бронях или истории — покажем сообщение. При успехе — возврат на доску (стол больше не существует).
    /// </summary>
    [RelayCommand]
    private async Task DeleteTableAsync()
    {
        if (Application.Current?.MainPage is not { } page) return;
        var confirm = await page.DisplayAlertAsync(
            "Удаление стола",
            $"Удалить стол {TableNumber}? Нельзя удалить стол с активными или будущими бронями — сначала завершите/отмените их.",
            "Удалить", "Отмена");
        if (!confirm) return;
        IsBusy = true;
        try
        {
            var ok = await _svc.DeleteTableAsync(TableNumber);
            if (ok)
            {
                await Shell.Current.GoToAsync("..");
                return;
            }
            SetLocalError(_svc.HasError ? _svc.ErrorMessage : "Не удалось удалить стол.");
            await RefreshStateAsync();
        }
        finally { IsBusy = false; }
    }

    private int _currentCapacity;

    private async Task RunActionAsync(Func<Task<bool>> action, string label)
    {
        IsBusy = true;
        try
        {
            var ok = await action();
            if (!ok)
                SetLocalError(_svc.HasError ? _svc.ErrorMessage : $"{label} не удалось.");
            else
            {
                ErrorMessage = string.Empty;
                OnPropertyChanged(nameof(HasError));
            }
            await RefreshStateAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SetLocalError(string msg)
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
}