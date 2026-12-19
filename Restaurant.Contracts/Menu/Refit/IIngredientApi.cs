using Refit;
using Restaurant.Contracts.Menu.DTO;

namespace Restaurant.Contracts.Menu.Refit;

public interface IIngredientApi
{
    // GET /api/ingredients?q=... — поиск по имени (case-insensitive, содержит). Без q — все.
    [Get("/api/ingredients")]
    Task<ApiResponse<IReadOnlyList<IngredientDto>>> SearchAsync(
        [Query] string? q = null, CancellationToken ct = default);

    // POST /api/ingredients — создать ингредиент. 201 / 200 (по OperationId).
    [Post("/api/ingredients")]
    Task<ApiResponse<IngredientDto>> CreateAsync(
        [Body] CreateIngredientRequest request, CancellationToken ct = default);
}