using Restaurant.Contracts.Bookings.DTO;

namespace Restaurant.Contracts.Bookings.Hubs.Events;

public sealed record TableCapacityChangedEvent(
    string TableNumber,
    TableOverviewDto Table,
    DateTime AtUtc);