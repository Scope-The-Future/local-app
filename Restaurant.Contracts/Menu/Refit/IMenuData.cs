using Refit;
using Restaurant.Contracts.Menu.DTO;

namespace Restaurant.Contracts.Menu.Refit;

public interface IMenuData
{
    [Get("/api/menu")]
    Task<ApiResponse<MenuDto>> GetMenuAsync(CancellationToken ct = default);

    [Get("/api/menu/availability")]
    Task<ApiResponse<IReadOnlyList<DishAvailabilityDto>>> GetAvailabilityAsync(CancellationToken ct = default);
}