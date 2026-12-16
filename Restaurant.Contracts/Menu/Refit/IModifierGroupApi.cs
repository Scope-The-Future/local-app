using Refit;
using Restaurant.Contracts.Menu.DTO;

namespace Restaurant.Contracts.Menu.Refit;

public interface IModifierGroupApi
{
    // GET /api/modifier-groups?q=... — поиск по имени (case-insensitive, содержит). Без q — все (с опциями).
    [Get("/api/modifier-groups")]
    Task<ApiResponse<IReadOnlyList<ModifierGroupDto>>> SearchAsync(
        [Query] string? q = null, CancellationToken ct = default);

    // POST /api/modifier-groups — создать группу (с опциями или без). 201 / 200 (по OperationId).
    [Post("/api/modifier-groups")]
    Task<ApiResponse<ModifierGroupDto>> CreateAsync(
        [Body] CreateModifierGroupRequest request, CancellationToken ct = default);

    // POST /api/modifier-groups/{groupId}/options — добавить опцию в существующую группу.
    [Post("/api/modifier-groups/{groupId}/options")]
    Task<ApiResponse<ModifierGroupDto>> AddOptionAsync(
        Guid groupId, [Body] CreateModifierOptionRequest request, CancellationToken ct = default);
}