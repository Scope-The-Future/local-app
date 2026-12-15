namespace Restaurant.Contracts.Bookings.DTO;

public sealed record AvailabilityResultDto(
    string TableNumber,
    DateTime From,
    DateTime To,
    bool Available,
    TableReservationDto? Conflict);