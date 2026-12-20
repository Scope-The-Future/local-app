using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using Restaurant.Contracts.Bookings.Hubs;
using Restaurant.Contracts.Bookings.Hubs.Events;

namespace Restaurant.Mobile.HostApp.Services;

public sealed class BookingHubService : IBookingHubService
{
    private readonly HubConnection _conn;
    private readonly ILogger<BookingHubService> _log;

    public HubConnectionState ConnectionState => _conn.State;

    public event EventHandler<TableStatusChangedEvent>? TableStatusChanged;
    public event EventHandler<TableCreatedEvent>? TableCreated;
    public event EventHandler<TableDeletedEvent>? TableDeleted;
    public event EventHandler<TableCapacityChangedEvent>? TableCapacityChanged;
    public event EventHandler<HubConnectionState>? ConnectionChanged;

    public BookingHubService(string hubUrl, ILogger<BookingHubService> logger)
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

        _conn.On<TableStatusChangedEvent>(nameof(IBookingHubClient.TableStatusChanged),
            e => TableStatusChanged?.Invoke(this, e));
        _conn.On<TableCreatedEvent>(nameof(IBookingHubClient.TableCreated),
            e => TableCreated?.Invoke(this, e));
        _conn.On<TableDeletedEvent>(nameof(IBookingHubClient.TableDeleted),
            e => TableDeleted?.Invoke(this, e));
        _conn.On<TableCapacityChangedEvent>(nameof(IBookingHubClient.TableCapacityChanged),
            e => TableCapacityChanged?.Invoke(this, e));

        _conn.Reconnecting += ex =>
        {
            _log.LogWarning(ex, "BookingHub reconnecting.");
            ConnectionChanged?.Invoke(this, HubConnectionState.Reconnecting);
            return Task.CompletedTask;
        };
        _conn.Reconnected += id =>
        {
            _log.LogInformation("BookingHub reconnected ({Id}).", id);
            ConnectionChanged?.Invoke(this, HubConnectionState.Connected);
            return Task.CompletedTask;
        };
        _conn.Closed += ex =>
        {
            _log.LogWarning(ex, "BookingHub closed.");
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