using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Mobile.HostApp.Services;
using Restaurant.Mobile.HostApp.Models;

namespace Restaurant.Mobile.HostApp.ViewModels;

public sealed partial class TablesViewModel : ObservableObject
{
    public IBookingService Booking { get; }

    public TablesViewModel(IBookingService booking) => Booking = booking;

    [RelayCommand]
    private async Task RefreshAsync() => await Booking.RefreshAsync();

    /// <summary>Тап по карточке стола → детальная страница.</summary>
    [RelayCommand]
    private Task OpenDetailAsync(TableRow? row)
        => row is null
            ? Task.CompletedTask
            : Shell.Current.GoToAsync($"tabledetail?tableNumber={Uri.EscapeDataString(row.TableNumber)}");

    /// <summary>Очный приход: занять стол сейчас (резерв now + сразу Seated).</summary>
    [RelayCommand]
    private async Task SeatWalkInAsync(TableRow? row)
    {
        if (row is not null) await Booking.SeatWalkInAsync(row.TableNumber);
    }

    /// <summary>Бронь по звонку: перейти к форме.</summary>
    [RelayCommand]
    private Task ReserveAsync(TableRow? row)
        => row is null
            ? Task.CompletedTask
            : Shell.Current.GoToAsync($"reserve?tableNumber={Uri.EscapeDataString(row.TableNumber)}");

    /// <summary>Гости пришли (сажать подтверждённую бронь).</summary>
    [RelayCommand]
    private async Task SeatAsync(TableRow? row)
    {
        if (row?.ActiveReservationId is { } id) await Booking.SeatAsync(id);
    }

    /// <summary>Освободить стол (завершить визит).</summary>
    [RelayCommand]
    private async Task CompleteAsync(TableRow? row)
    {
        if (row?.ActiveReservationId is { } id) await Booking.CompleteAsync(id);
    }

    /// <summary>Отменить бронь.</summary>
    [RelayCommand]
    private async Task CancelAsync(TableRow? row)
    {
        if (row?.ActiveReservationId is { } id) await Booking.CancelAsync(id, "Отмена на стойке");
    }

    /// <summary>
    /// Кнопка «Добавить стол» (внизу страницы)
    /// </summary>
    [RelayCommand]
    private async Task CreateTableAsync()
    {
        if (Application.Current?.MainPage is not { } page) return;

        var number = await page.DisplayPromptAsync(
            "Новый стол", "Номер (до 16 символов)", accept: "Далее", cancel: "Отмена",
            maxLength: 16, keyboard: Keyboard.Text);
        if (string.IsNullOrWhiteSpace(number)) return;
        number = number.Trim();

        var capacityStr = await page.DisplayPromptAsync(
            "Новый стол", $"Вместимость для «{number}» (1–64)", accept: "Создать", cancel: "Отмена",
            keyboard: Keyboard.Numeric);
        if (string.IsNullOrWhiteSpace(capacityStr)) return;
        if (!int.TryParse(capacityStr.Trim(), out var capacity) || capacity < 1 || capacity > 64)
        {
            await page.DisplayAlertAsync("Ошибка", "Вместимость — целое от 1 до 64.", "Понятно");
            return;
        }

        await Booking.CreateTableAsync(number, capacity);
    }
}
