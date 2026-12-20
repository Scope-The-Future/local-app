using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Mobile.HostApp.Models;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.HostApp.Services;

public interface IBookingService
{
    /// <summary>Доска столов — главный экран. Перестраивается при <see cref="RefreshAsync"/> и по хабу.</summary>
    ObservableCollection<TableRow> Tables { get; }

    bool IsBusy { get; }
    string ErrorMessage { get; }
    bool HasError { get; }

    /// <summary>Статус SignalR-соединения с хабом /hubs/tables (для бейджа на доске).</summary>
    string ConnectionStateText { get; }
    bool IsConnected { get; }

    /// <summary>Перезагрузка доски (кнопка «Обновить» / старт / после действия / реконнект хаба).</summary>
    Task RefreshAsync();

    /// <summary>Старт SignalR-подключения к /hubs/tables (вызывается из App.OnStart).</summary>
    Task StartHubAsync();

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

    /// <summary>Создать стол (POST /api/tables). Idempotent по Number: повтор = 200, вернёт существующий.</summary>
    /// <returns>Созданный/существующий стол или null при ошибке (сообщение в <see cref="ErrorMessage"/>).</returns>
    Task<TableOverviewDto?> CreateTableAsync(string number, int capacity);

    /// <summary>Изменить вместимость (PATCH /api/tables/{n}/capacity). 409 если активная бронь превысит новую.</summary>
    Task<bool> UpdateCapacityAsync(string tableNumber, int newCapacity);

    /// <summary>Удалить стол (DELETE /api/tables/{n}). 409 если есть активные/будущие брони или история.</summary>
    Task<bool> DeleteTableAsync(string tableNumber);

    /// <summary>Состояние стола (для детальной страницы).</summary>
    Task<TableStateDto?> GetStateAsync(string tableNumber);

    /// <summary>Брони стола (для детальной страницы — список всех/будущих).</summary>
    Task<IReadOnlyList<ReservationRow>> ListReservationsAsync(string tableNumber);

    /// <summary>Брони стола за окно [fromUtc, toUtc) — для графика занятости по часам.</summary>
    Task<IReadOnlyList<ReservationRow>> ListReservationsAsync(string tableNumber, DateTime? fromUtc, DateTime? toUtc);
}
