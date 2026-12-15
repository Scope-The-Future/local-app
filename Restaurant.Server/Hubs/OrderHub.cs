using Microsoft.AspNetCore.SignalR;
using Restaurant.Contracts.Orders.Hubs;

namespace Restaurant.Server.Hubs;

public sealed class OrderHub : Hub<IOrderHubClient>
{
    private readonly ILogger<OrderHub> _log;

    public OrderHub(ILogger<OrderHub> log) => _log = log;

    public override Task OnConnectedAsync()
    {
        _log.LogInformation("OrderHub client connected: {ConnId}", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _log.LogInformation("OrderHub client disconnected: {ConnId}", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
