using Restaurant.Domain;

namespace Restaurant.Contracts.Bookings.DTO;

public sealed record TableReservationDto(
    Guid ReservationId,
    Guid RestaurantTableId,
    string? TableNumber,
    int TableCapacity,
    DateTime StartsAt,
    DateTime EndsAt,
    int DurationMinutes,
    ReservationStatus Status,
    string? GuestName,
    int? GuestCount,
    string? Phone,
    string? Notes,
    Guid OperationId,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? EndedAt,
    string? CancelReason);