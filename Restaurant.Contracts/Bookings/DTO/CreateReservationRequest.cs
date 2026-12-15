namespace Restaurant.Contracts.Bookings.DTO;

public sealed record CreateReservationRequest(
    Guid OperationId,
    DateTime StartsAt,
    int DurationMinutes,
    string? GuestName = null,
    int? GuestCount = null,
    string? Phone = null,
    string? Notes = null);