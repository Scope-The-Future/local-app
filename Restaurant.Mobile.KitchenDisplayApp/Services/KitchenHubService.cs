using Microsoft.Extensions.Logging;
using Restaurant.Contracts.Orders.Hubs;
using Restaurant.Contracts.Orders.Hubs.Events;
using Microsoft.AspNetCore.SignalR.Client;


namespace Restaurant.Mobile.KitchenDisplayApp.Services;

public sealed class KitchenHubService : IKitchenHubService
{
    private readonly HubConnection _conn;
    private readonly ILogger<KitchenHubService> _log;

    public HubConnectionState ConnectionState => _conn.State;

    public event EventHandler<OrderCreatedEvent>? OrderCreated;
    public event EventHandler<OrderItemsAddedEvent>? OrderItemsAdded;
    public event EventHandler<OrderItemStatusChangedEvent>? OrderItemStatusChanged;
    public event EventHandler<OrderStatusChangedEvent>? OrderStatusChanged;
    public event EventHandler<OrderCancelledEvent>? OrderCancelled;
    public event EventHandler<HubConnectionState>? ConnectionChanged;

    public KitchenHubService(string hubUrl, ILogger<KitchenHubService> logger)
    {
        _log = logger;
        _conn = new HubConnectionBuilder()
            .WithUrl(hubUrl)
            .WithAutomaticReconnect(new[]
            {
                TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5),
                TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30),
            })
            .ConfigureLogging(lb => lb.SetMinimumLevel(LogLevel.Warning))
            .Build();

        // Имена методов = nameof(IOrderHubClient.*) — точно как в контракте.
        _conn.On<OrderCreatedEvent>(nameof(IOrderHubClient.OrderCreated),
            e => OrderCreated?.Invoke(this, e));
        _conn.On<OrderItemsAddedEvent>(nameof(IOrderHubClient.OrderItemsAdded),
            e => OrderItemsAdded?.Invoke(this, e));
        _conn.On<OrderItemStatusChangedEvent>(nameof(IOrderHubClient.OrderItemStatusChanged),
            e => OrderItemStatusChanged?.Invoke(this, e));
        _conn.On<OrderStatusChangedEvent>(nameof(IOrderHubClient.OrderStatusChanged),
            e => OrderStatusChanged?.Invoke(this, e));
        _conn.On<OrderCancelledEvent>(nameof(IOrderHubClient.OrderCancelled),
            e => OrderCancelled?.Invoke(this, e));

        _conn.Reconnecting += ex =>
        {
            _log.LogWarning(ex, "Hub reconnecting");
            ConnectionChanged?.Invoke(this, HubConnectionState.Reconnecting);
            return Task.CompletedTask;
        };
        _conn.Reconnected += id =>
        {
            _log.LogInformation("Hub reconnected ({Id})", id);
            ConnectionChanged?.Invoke(this, HubConnectionState.Connected);
            return Task.CompletedTask;
        };
        _conn.Closed += ex =>
        {
            _log.LogWarning(ex, "Hub closed");
            ConnectionChanged?.Invoke(this, HubConnectionState.Disconnected);
            return Task.CompletedTask;
        };
    }

    public async Task StartAsync(CancellationToken ct)
    {
        if (_conn.State is HubConnectionState.Connected or HubConnectionState.Connecting) return;
        await _conn.StartAsync(ct);
        ConnectionChanged?.Invoke(this, _conn.State);
    }
}
