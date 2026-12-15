namespace Restaurant.Contracts.Bookings.DTO;

public sealed record CancelReservationRequest(string? Reason = null);