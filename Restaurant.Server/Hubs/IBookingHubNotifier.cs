using Restaurant.Contracts.Bookings.DTO;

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

