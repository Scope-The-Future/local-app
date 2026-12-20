using Microsoft.AspNetCore.SignalR.Client;
using Restaurant.Contracts.Bookings.Hubs.Events;

namespace Restaurant.Mobile.HostApp.Services;

public interface IBookingHubService
{
    HubConnectionState ConnectionState { get; }

    event EventHandler<TableStatusChangedEvent>? TableStatusChanged;
    event EventHandler<TableCreatedEvent>? TableCreated;
    event EventHandler<TableDeletedEvent>? TableDeleted;
    event EventHandler<TableCapacityChangedEvent>? TableCapacityChanged;
    event EventHandler<HubConnectionState>? ConnectionChanged;

    Task StartAsync(CancellationToken ct);
}
