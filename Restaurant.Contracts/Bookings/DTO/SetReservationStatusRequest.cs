using Restaurant.Domain;
namespace Restaurant.Contracts.Bookings.DTO;

public sealed record SetReservationStatusRequest(
    ReservationStatus Status,
    Guid? OperationId = null);