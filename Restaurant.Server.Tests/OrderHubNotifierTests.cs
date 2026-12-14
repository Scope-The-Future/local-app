using Microsoft.AspNetCore.SignalR;
using Moq;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Contracts.Orders.Hubs;
using Restaurant.Contracts.Orders.Hubs.Events;
using Restaurant.Domain;
using Restaurant.Server.Hubs;

namespace Restaurant.Server.Tests;

/// <summary>
/// Отдельно проверяем РЕАЛЬНЫЙ OrderHubNotifier: мокаем IHubContext (через Moq) и сверяем, что
/// каждый Notify-метод вызывает у Clients.All нужный метод IOrderHubClient с корректным payload'ом.
/// Это и есть «смоделированное клиентское приложение» на уровне хаба.
/// </summary>
public class OrderHubNotifierTests
{
    private static (OrderHubNotifier notifier, Mock<IOrderHubClient> client) Make()
    {
        var client = new Mock<IOrderHubClient>();
        var clients = new Mock<IHubClients<IOrderHubClient>>();
        clients.SetupGet(c => c.All).Returns(client.Object);
        var hub = new Mock<IHubContext<OrderHub, IOrderHubClient>>();
        hub.SetupGet(h => h.Clients).Returns(clients.Object);
        return (new OrderHubNotifier(hub.Object), client);
    }

    private static OrderDto DummyOrderDto(Guid id) =>
        new(id, 1, null, null, (short)2, OrderSource.Hall, OrderStatus.Accepted, null,
            0m, Guid.NewGuid(), DateTime.UtcNow, null, null, Array.Empty<OrderItemDto>());

    [Fact]
    public async Task NotifyOrderCreated_dispatches_OrderCreated_to_all_clients()
    {
        var (notifier, client) = Make();
        var orderId = Guid.NewGuid();
        var dto = DummyOrderDto(orderId);
        var at = DateTime.UtcNow;

        await notifier.NotifyOrderCreatedAsync(orderId, dto, at);

        client.Verify(c => c.OrderCreated(It.Is<OrderCreatedEvent>(e => e.OrderId == orderId && e.Order == dto && e.AtUtc == at)), Times.Once);
        client.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task NotifyOrderCancelled_dispatches_with_reason()
    {
        var (notifier, client) = Make();
        var orderId = Guid.NewGuid();
        var dto = DummyOrderDto(orderId);

        await notifier.NotifyOrderCancelledAsync(orderId, dto, "kitchen incident", DateTime.UtcNow);

        client.Verify(c => c.OrderCancelled(It.Is<OrderCancelledEvent>(e => e.OrderId == orderId && e.Reason == "kitchen incident")), Times.Once);
        client.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task NotifyItemStatusChanged_dispatches_old_and_new()
    {
        var (notifier, client) = Make();
        var orderId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        await notifier.NotifyItemStatusChangedAsync(orderId, itemId, OrderItemStatus.Accepted, OrderItemStatus.InProgress, DateTime.UtcNow);

        client.Verify(c => c.OrderItemStatusChanged(It.Is<OrderItemStatusChangedEvent>(e => e.OrderId == orderId && e.ItemId == itemId && e.OldStatus == OrderItemStatus.Accepted && e.NewStatus == OrderItemStatus.InProgress)), Times.Once);
        client.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task NotifyOrderStatusChanged_dispatches_old_and_new()
    {
        var (notifier, client) = Make();
        var orderId = Guid.NewGuid();

        await notifier.NotifyOrderStatusChangedAsync(orderId, OrderStatus.Cooking, OrderStatus.Ready, DateTime.UtcNow);

        client.Verify(c => c.OrderStatusChanged(It.Is<OrderStatusChangedEvent>(e => e.OrderId == orderId && e.OldStatus == OrderStatus.Cooking && e.NewStatus == OrderStatus.Ready)), Times.Once);
        client.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task NotifyOrderItemsAdded_dispatches_items_and_total()
    {
        var (notifier, client) = Make();
        var orderId = Guid.NewGuid();

        await notifier.NotifyOrderItemsAddedAsync(orderId, Array.Empty<OrderItemDto>(), 650m, DateTime.UtcNow);

        client.Verify(c => c.OrderItemsAdded(It.Is<OrderItemsAddedEvent>(e => e.OrderId == orderId && e.TotalAmount == 650m && e.AddedItems.Count == 0)), Times.Once);
        client.VerifyNoOtherCalls();
    }
}
