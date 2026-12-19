using Restaurant.Contracts.Bookings.DTO;

namespace Restaurant.Contracts.Bookings.Hubs.Events;

public sealed record TableCreatedEvent(
    string TableNumber,
    TableOverviewDto Table,
    DateTime AtUtc);