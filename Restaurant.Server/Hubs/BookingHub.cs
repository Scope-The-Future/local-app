using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Bookings.Hubs;

namespace Restaurant.Server.Hubs;

public sealed class BookingHub : Hub<IBookingHubClient>
{
    private readonly ILogger<BookingHub> _log;

    public BookingHub(ILogger<BookingHub> log) => _log = log;

    public override Task OnConnectedAsync()
    {
        _log.LogInformation("BookingHub client connected: {ConnId}", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _log.LogInformation("BookingHub client disconnected: {ConnId}", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}