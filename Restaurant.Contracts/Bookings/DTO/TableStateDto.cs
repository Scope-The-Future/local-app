using Restaurant.Domain;

namespace Restaurant.Contracts.Bookings.DTO;

public sealed record TableStateDto(
    string TableNumber,
    int Capacity,
    TableOccupancy Occupancy,
    TableReservationDto? ActiveReservation,
    TableReservationDto? NextReservation,
    DateTime CheckedAt);