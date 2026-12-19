using Refit;
using Restaurant.Contracts.Menu.DTO;

namespace Restaurant.Contracts.Menu.Refit;

public interface IStopListApi
{
    // GET /api/stoplist — текущий стоп-лист (MenuItemId + имя/код блюда + причина + момент).
    [Get("/api/stoplist")]
    Task<ApiResponse<IReadOnlyList<StopListItemDto>>> ListAsync(CancellationToken ct = default);

    // POST /api/stoplist — добавить блюдо в стоп-лист. Идемпотентно по MenuItemId: повтор → обновить Reason, 200.
    [Post("/api/stoplist")]
    Task<ApiResponse<StopListItemDto>> AddAsync(
        [Body] AddToStopListRequest request, CancellationToken ct = default);

    // PATCH /api/stoplist/{menuItemId} — изменить причину.
    [Patch("/api/stoplist/{menuItemId}")]
    Task<ApiResponse<StopListItemDto>> UpdateReasonAsync(
        Guid menuItemId, [Body] UpdateStopListRequest request, CancellationToken ct = default);

    // DELETE /api/stoplist/{menuItemId} — убрать блюдо из стоп-листа.
    [Delete("/api/stoplist/{menuItemId}")]
    Task<IApiResponse> RemoveAsync(Guid menuItemId, CancellationToken ct = default);
}