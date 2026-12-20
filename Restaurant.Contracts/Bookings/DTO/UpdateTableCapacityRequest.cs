using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Contracts.Bookings.DTO;

public sealed record UpdateTableCapacityRequest(
    int Capacity,
    Guid? OperationId = null);