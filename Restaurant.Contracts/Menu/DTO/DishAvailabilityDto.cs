namespace Restaurant.Contracts.Menu.DTO;

public sealed record DishAvailabilityDto(
    Guid DishId,
    bool IsAvailable,
    decimal? LocalPrice
);