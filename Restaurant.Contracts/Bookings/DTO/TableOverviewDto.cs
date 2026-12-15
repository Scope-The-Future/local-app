using Restaurant.Domain;
namespace Restaurant.Contracts.Bookings.DTO;

public sealed record TableOverviewDto(
    string TableNumber,
    int Capacity,
    TableOccupancy Occupancy,
    TableReservationDto? ActiveReservation);