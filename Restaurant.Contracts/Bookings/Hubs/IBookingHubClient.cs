using Restaurant.Contracts.Bookings.Hubs.Events;

namespace Restaurant.Contracts.Bookings.Hubs;

public interface IBookingHubClient
{
    /// <summary>Состояние стола изменилось (резерв/сажать/завершить/отмена/NoShow)</summary>
    Task TableStatusChanged(TableStatusChangedEvent e);

    /// <summary>Стол создан (из POST /api/tables). Отдельное событие: доска выросла на строку</summary>
    Task TableCreated(TableCreatedEvent e);

    /// <summary>Стол удалён (из DELETE /api/tables/{tableNumber})</summary>
    Task TableDeleted(TableDeletedEvent e);

    /// <summary>Вместимость стола изменена (из PATCH .../capacity)</summary>
    Task TableCapacityChanged(TableCapacityChangedEvent e);
}