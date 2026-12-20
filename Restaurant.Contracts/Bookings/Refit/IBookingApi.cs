using Refit;
using Restaurant.Contracts.Bookings.DTO;
namespace Restaurant.Contracts.Bookings.Refit;

public interface IBookingApi
{
    // GET /api/tables?at=...
    [Get("/api/tables")]
    Task<ApiResponse<IReadOnlyList<TableOverviewDto>>> ListTablesAsync(
        [Query] DateTime? at = null, CancellationToken ct = default);

    // GET /api/tables/{tableNumber}/state?at=...
    [Get("/api/tables/{tableNumber}/state")]
    Task<ApiResponse<TableStateDto>> GetTableStateAsync(
        string tableNumber, [Query] DateTime? at = null, CancellationToken ct = default);

    // GET /api/tables/{tableNumber}/availability?from=...&to=...
    [Get("/api/tables/{tableNumber}/availability")]
    Task<ApiResponse<AvailabilityResultDto>> CheckAvailabilityAsync(
        string tableNumber,
        [Query] DateTime from,
        [Query] DateTime to,
        CancellationToken ct = default);

    // GET /api/tables/{tableNumber}/reservations?from=...&to=...
    [Get("/api/tables/{tableNumber}/reservations")]
    Task<ApiResponse<IReadOnlyList<TableReservationDto>>> ListReservationsAsync(
        string tableNumber,
        [Query] DateTime? from = null,
        [Query] DateTime? to = null,
        CancellationToken ct = default);

    // POST /api/tables/{tableNumber}/reservations
    [Post("/api/tables/{tableNumber}/reservations")]
    Task<ApiResponse<TableReservationDto>> ReserveAsync(
        string tableNumber, [Body] CreateReservationRequest request, CancellationToken ct = default);

    // GET /api/reservations/{reservationId}
    [Get("/api/reservations/{reservationId}")]
    Task<ApiResponse<TableReservationDto>> GetReservationAsync(
        Guid reservationId, CancellationToken ct = default);

    // POST /api/reservations/{reservationId}/cancel
    [Post("/api/reservations/{reservationId}/cancel")]
    Task<ApiResponse<TableReservationDto>> CancelAsync(
        Guid reservationId, [Body] CancelReservationRequest request, CancellationToken ct = default);

    // POST /api/reservations/{reservationId}/status
    [Post("/api/reservations/{reservationId}/status")]
    Task<ApiResponse<TableReservationDto>> SetStatusAsync(
        Guid reservationId, [Body] SetReservationStatusRequest request, CancellationToken ct = default);

    // POST /api/tables — создать стол (номер + вместимость). Idempotent по OperationId.
    [Post("/api/tables")]
    Task<ApiResponse<TableOverviewDto>> CreateTableAsync(
        [Body] CreateTableRequest request, CancellationToken ct = default);

    // DELETE /api/tables/{tableNumber} — удалить стол (нельзя с активными бронями → 409).
    [Delete("/api/tables/{tableNumber}")]
    Task<IApiResponse> DeleteTableAsync(
        string tableNumber, CancellationToken ct = default);

    // PATCH /api/tables/{tableNumber}/capacity — изменить вместимость стола.
    [Patch("/api/tables/{tableNumber}/capacity")]
    Task<ApiResponse<TableOverviewDto>> UpdateTableCapacityAsync(
        string tableNumber, [Body] UpdateTableCapacityRequest request, CancellationToken ct = default);
}