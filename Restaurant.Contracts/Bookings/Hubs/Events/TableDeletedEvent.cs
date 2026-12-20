namespace Restaurant.Contracts.Bookings.Hubs.Events;

public sealed record TableDeletedEvent(
    string TableNumber,
    DateTime AtUtc);