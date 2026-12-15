using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Mobile.HostApp.Services;
using Restaurant.Mobile.HostApp.Models;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.HostApp.ViewModels;


/// <summary>
/// Форма «Бронь по звонку»: гость звонит, хост создаёт подтверждённую бронь на будущее окно.
/// Дату/время выбора хост указывает локально; при отправке конвертируем в UTC. 
/// </summary>
public sealed partial class ReserveViewModel : ObservableObject
{
    private readonly IBookingService _svc;
    public string TableNumber { get; private set; } = "";

    [ObservableProperty] public partial string Title { get; set; } = "Бронь по звонку";
    [ObservableProperty] public partial string GuestName { get; set; } = "";
    [ObservableProperty] public partial string Phone { get; set; } = "";
    [ObservableProperty] public partial string GuestCountText { get; set; } = "";
    [ObservableProperty] public partial DateTime StartDate { get; set; }
    [ObservableProperty] public partial TimeSpan StartTime { get; set; }
    [ObservableProperty] public partial DurationOption? SelectedDuration { get; set; }
    [ObservableProperty] public partial string Notes { get; set; } = "";
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public ObservableCollection<DurationOption> Durations { get; } = new()
    {
        new("1 час", 60),
        new("1,5 часа", 90),
        new("2 часа", 120),
        new("3 часа", 180),
        new("4 часа", 240),
    };

    public ReserveViewModel(IBookingService svc)
    {
        _svc = svc;
        var nextHour = DateTime.Now.AddHours(1);
        StartDate = nextHour.Date;
        StartTime = nextHour.TimeOfDay;
        SelectedDuration = Durations[1]; // 1.5ч по умолчанию
    }

    public Task LoadAsync(string tableNumber)
    {
        TableNumber = tableNumber;
        Title = $"Бронь · стол {tableNumber}";
        return Task.CompletedTask;
    }

    public bool CanSubmit => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task SubmitAsync()
    {
        // Сбрасываем ошибку перед попыткой.
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(HasError));

        if (SelectedDuration is null)
        {
            SetLocalError("Выберите длительность.");
            return;
        }

        var startLocal = StartDate.Date.Add(StartTime);
        if (startLocal < DateTime.Now)
        {
            SetLocalError("Выберите будущее время начала.");
            return;
        }

        IsBusy = true;
        try
        {
            int? guestCount = int.TryParse(GuestCountText?.Trim(), out var v) && v > 0 ? v : null;
            var startUtc = TimeZoneInfo.ConvertTimeToUtc(startLocal);

            var ok = await _svc.ReserveAsync(TableNumber, startUtc, SelectedDuration.Minutes,
                string.IsNullOrWhiteSpace(GuestName) ? null : GuestName.Trim(),
                guestCount,
                string.IsNullOrWhiteSpace(Phone) ? null : Phone.Trim(),
                string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim());

            if (ok)
            {
                await Shell.Current.GoToAsync("..");
            }
            else
            {
                SetLocalError(_svc.HasError
                    ? _svc.ErrorMessage
                    : "Не удалось создать бронь — стол может быть занят на это время.");
            }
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

    [RelayCommand]
    private Task CancelFormAsync() => Shell.Current.GoToAsync("..");

    partial void OnIsBusyChanged(bool value) => SubmitCommand.NotifyCanExecuteChanged();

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