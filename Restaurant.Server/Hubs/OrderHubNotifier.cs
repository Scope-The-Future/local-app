using Microsoft.AspNetCore.SignalR;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Contracts.Orders.Hubs;
using Restaurant.Contracts.Orders.Hubs.Events;
using Restaurant.Domain;

namespace Restaurant.Server.Hubs;

public sealed class OrderHubNotifier : IOrderHubNotifier
{
    private readonly IHubContext<OrderHub, IOrderHubClient> _hub;

    public OrderHubNotifier(IHubContext<OrderHub, IOrderHubClient> hub) => _hub = hub;

    public Task NotifyItemStatusChangedAsync(
        Guid orderId, Guid itemId,
        OrderItemStatus oldStatus, OrderItemStatus newStatus, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.OrderItemStatusChanged(
            new OrderItemStatusChangedEvent(orderId, itemId, oldStatus, newStatus, atUtc));

    public Task NotifyOrderStatusChangedAsync(
        Guid orderId,
        OrderStatus oldStatus, OrderStatus newStatus, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.OrderStatusChanged(
            new OrderStatusChangedEvent(orderId, oldStatus, newStatus, atUtc));

    public Task NotifyOrderItemsAddedAsync(
        Guid orderId, IReadOnlyList<OrderItemDto> addedItems, decimal totalAmount, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.OrderItemsAdded(
            new OrderItemsAddedEvent(orderId, addedItems, totalAmount, atUtc));

    public Task NotifyOrderCreatedAsync(
        Guid orderId, OrderDto order, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.OrderCreated(
            new OrderCreatedEvent(orderId, order, atUtc));

    public Task NotifyOrderCancelledAsync(
        Guid orderId, OrderDto order, string? reason, DateTime atUtc,
        CancellationToken ct = default)
        => _hub.Clients.All.OrderCancelled(
            new OrderCancelledEvent(orderId, order, reason, atUtc));
}