using Microsoft.AspNetCore.SignalR;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Domain;
using Restaurant.Contracts.Bookings.Hubs;
using Restaurant.Contracts.Bookings.Hubs.Events;

namespace Restaurant.Server.Hubs;

public sealed class BookingHubNotifier : IBookingHubNotifier
{
    private readonly IHubContext<BookingHub, IBookingHubClient> _hub;

    public BookingHubNotifier(IHubContext<BookingHub, IBookingHubClient> hub) => _hub = hub;

    // Локальные клиенты (доска хоста) следят за СТОЛАМИ, не за отдельными бронями:
    // событие статуса брони предназначено облаку (см. BookingHubNotifierWithSync),
    // поэтому здесь осознанный no-op — интерфейс расширен, чтобы декоратор мог
    // перехватывать смены статуса брони единообразно для всех путей (HTTP + WS).
    public Task NotifyReservationStatusChangedAsync(
        Guid reservationId, string tableNumber,
        ReservationStatus? oldStatus, ReservationStatus newStatus,
        string? reason, DateTime atUtc,
        CancellationToken ct = default)
        => Task.CompletedTask;

    public Task NotifyTableStatusChangedAsync(
        string tableNumber, TableOverviewDto table, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.TableStatusChanged(
            new TableStatusChangedEvent(tableNumber, table, atUtc));

    public Task NotifyTableCreatedAsync(
        string tableNumber, TableOverviewDto table, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.TableCreated(
            new TableCreatedEvent(tableNumber, table, atUtc));

    public Task NotifyTableDeletedAsync(
        string tableNumber, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.TableDeleted(
            new TableDeletedEvent(tableNumber, atUtc));

    public Task NotifyTableCapacityChangedAsync(
        string tableNumber, TableOverviewDto table, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.TableCapacityChanged(
            new TableCapacityChangedEvent(tableNumber, table, atUtc));
}
