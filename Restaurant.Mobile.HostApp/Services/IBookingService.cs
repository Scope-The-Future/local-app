using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Mobile.HostApp.Models;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.HostApp.Services;

public interface IBookingService
{
    /// <summary>Доска столов — главный экран. Перестраивается при <see cref="RefreshAsync"/>.</summary>
    ObservableCollection<TableRow> Tables { get; }

    bool IsBusy { get; }
    string ErrorMessage { get; }
    bool HasError { get; }

    /// <summary>Перезагрузка доски (кнопка «Обновить» / старт / после действия).</summary>
    Task RefreshAsync();

    /// <summary>Забронировать по звонку: создаёт Confirmed бронь на окно [startsAtUtc, +duration).</summary>
    Task<bool> ReserveAsync(string tableNumber, DateTime startsAtUtc, int durationMinutes,
        string? guestName, int? guestCount, string? phone, string? notes);

    /// <summary>Очный приход: создаёт бронь с началом «сейчас» и сразу переводит в Seated.</summary>
    Task<bool> SeatWalkInAsync(string tableNumber);

    /// <summary>Гости пришли (подтверждённая бронь → Seated).</summary>
    Task<bool> SeatAsync(Guid reservationId);

    /// <summary>Освободить стол (Seated → Completed).</summary>
    Task<bool> CompleteAsync(Guid reservationId);

    /// <summary>Отменить бронь (Confirmed → Cancelled).</summary>
    Task<bool> CancelAsync(Guid reservationId, string? reason);

    /// <summary>Состояние стола (для детальной страницы).</summary>
    Task<TableStateDto?> GetStateAsync(string tableNumber);

    /// <summary>Брони стола (для детальной страницы — список всех/будущих).</summary>
    Task<IReadOnlyList<ReservationRow>> ListReservationsAsync(string tableNumber);
}