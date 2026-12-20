using Restaurant.Contracts.Bookings.DTO;

namespace Restaurant.Contracts.Bookings.Hubs.Events;

public sealed record TableStatusChangedEvent(
    string TableNumber,
    TableOverviewDto Table,
    DateTime AtUtc);