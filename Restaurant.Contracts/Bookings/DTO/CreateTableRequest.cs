namespace Restaurant.Contracts.Bookings.DTO;

public sealed record CreateTableRequest(
    Guid OperationId,
    string Number,
    int Capacity);
