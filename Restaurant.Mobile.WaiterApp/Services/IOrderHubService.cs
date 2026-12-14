using Microsoft.AspNetCore.SignalR.Client;
using Restaurant.Contracts.Orders.Hubs.Events;

namespace Restaurant.Mobile.WaiterApp.Services;

public interface IOrderHubService
{
    HubConnectionState ConnectionState { get; }

    event EventHandler<OrderCreatedEvent>? OrderCreated;
    event EventHandler<OrderItemsAddedEvent>? OrderItemsAdded;
    event EventHandler<OrderItemStatusChangedEvent>? OrderItemStatusChanged;
    event EventHandler<OrderStatusChangedEvent>? OrderStatusChanged;
    event EventHandler<OrderCancelledEvent>? OrderCancelled;
    event EventHandler<HubConnectionState>? ConnectionChanged;

    Task StartAsync(CancellationToken ct);
}