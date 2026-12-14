using Restaurant.Contracts.Orders.Hubs.Events;
using Microsoft.AspNetCore.SignalR.Client;

namespace Restaurant.Mobile.KitchenDisplayApp.Services;

public interface IKitchenHubService
{
    HubConnectionState ConnectionState { get; }

    event EventHandler<OrderCreatedEvent>? OrderCreated;
    event EventHandler<OrderItemsAddedEvent>? OrderItemsAdded;
    event EventHandler<OrderItemStatusChangedEvent>? OrderItemStatusChanged;
    event EventHandler<OrderStatusChangedEvent>? OrderStatusChanged;
    event EventHandler<OrderCancelledEvent>? OrderCancelled;

    /// <summary>Поднимается при Connecting/Reconnecting/Connected/Disconnected.</summary>
    event EventHandler<HubConnectionState>? ConnectionChanged;

    Task StartAsync(CancellationToken ct);
}
