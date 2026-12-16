using Refit;
using Restaurant.Contracts.Menu.DTO;

namespace Restaurant.Contracts.Menu.Refit;

public interface IChefMenuApi
{
    // GET /api/menu — текущее меню (блюда + группы). Кэшируется клиентом на смену.
    [Get("/api/menu")]
    Task<ApiResponse<MenuDto>> GetMenuAsync(CancellationToken ct = default);

    // GET /api/menu/availability — свежий слой точки (IsAvailable/LocalPrice).
    [Get("/api/menu/availability")]
    Task<ApiResponse<IReadOnlyList<DishAvailabilityDto>>> GetAvailabilityAsync(CancellationToken ct = default);

    // GET /api/menu/dishes — каталог блюд (для шефа: все, включая Draft/Archived; ?status= для фильтра).
    [Get("/api/menu/dishes")]
    Task<ApiResponse<IReadOnlyList<DishFullDto>>> ListDishesAsync(
        [Query] string? status = null, CancellationToken ct = default);

    // GET /api/menu/dishes/{id} — одно блюдо.
    [Get("/api/menu/dishes/{dishId}")]
    Task<ApiResponse<DishFullDto>> GetDishAsync(Guid dishId, CancellationToken ct = default);

    // POST /api/menu/dishes — создать блюдо (multipart: «dish»=JSON, «image»=опционально фото).
    // Status всегда Draft на сервере. Возвращает созданное блюдо (201) или существующее по OperationId (200).
    [Multipart]
    [Post("/api/menu/dishes")]
    Task<ApiResponse<DishFullDto>> CreateDishAsync(
        [AliasAs("dish")] StreamPart dishJson,
        [AliasAs("image")] StreamPart image,
        CancellationToken ct = default);

    // POST /api/menu/dishes/{dishId}/image — загрузить/заменить фото блюда отдельно.
    [Multipart]
    [Post("/api/menu/dishes/{dishId}/image")]
    Task<ApiResponse<DishImageDto>> UploadDishImageAsync(
        Guid dishId, [AliasAs("image")] StreamPart image, CancellationToken ct = default);
}