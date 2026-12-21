using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Domain;

namespace Restaurant.Server.Hubs;

public interface IBookingHubNotifier
{
    /// <summary>Состояние стола изменилось (резерв/сажать/завершить/отмена/NoShow).
    /// Payload — полный обзор стола на момент изменения.</summary>
    Task NotifyTableStatusChangedAsync(
        string tableNumber,
        TableOverviewDto table,
        DateTime atUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Статус брони изменился (confirmed → seated → completed и т.д.; отмена — с reason).
    /// Контракт облака (booking-service, событие «reservation.status_changed»): обязательны
    /// reservation_id и new_status; old_status/reason/at опциональны, но используются сайтом.
    /// Эмитится из операций брони (Reserve/Cancel/SetStatus — и контроллер, и WS-путь),
    /// а НЕ из смены занятости стола: событие стола принципиально не может выразить
    /// «бронь отменена/завершена» — ActiveReservation в этот момент уже null.
    /// </summary>
    Task NotifyReservationStatusChangedAsync(
        Guid reservationId,
        string tableNumber,
        ReservationStatus? oldStatus,
        ReservationStatus newStatus,
        string? reason,
        DateTime atUtc,
        CancellationToken ct = default);

    /// <summary>Стол создан (из POST /api/tables).</summary>
    Task NotifyTableCreatedAsync(
        string tableNumber,
        TableOverviewDto table,
        DateTime atUtc,
        CancellationToken ct = default);

    /// <summary>Стол удалён (из DELETE /api/tables/{tableNumber}).</summary>
    Task NotifyTableDeletedAsync(
        string tableNumber,
        DateTime atUtc,
        CancellationToken ct = default);

    /// <summary>Вместимость стола изменена (из PATCH .../capacity).</summary>
    Task NotifyTableCapacityChangedAsync(
        string tableNumber,
        TableOverviewDto table,
        DateTime atUtc,
        CancellationToken ct = default);
}


