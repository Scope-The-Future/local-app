using Refit;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;

namespace Restaurant.Contracts.Orders.Refit;

public interface IOrderApi
{
    // GET /api/orders?status=...&source=...
    [Get("/api/orders")]
    Task<ApiResponse<IReadOnlyList<OrderSummaryDto>>> ListAsync(
        [Query] OrderStatus? status = null,
        [Query] OrderSource? source = null,
        CancellationToken ct = default);

    // GET /api/orders/{orderId}
    [Get("/api/orders/{orderId}")]
    Task<ApiResponse<OrderDto>> GetAsync(Guid orderId, CancellationToken ct = default);

    // GET /api/order-items/{itemId}
    [Get("/api/order-items/{itemId}")]
    Task<ApiResponse<OrderItemDto>> GetItemAsync(Guid itemId, CancellationToken ct = default);

    // POST /api/orders — идемпотентное создание (повтор OperationId => вернёт существующий, 200)
    [Post("/api/orders")]
    Task<ApiResponse<OrderDto>> CreateAsync([Body] CreateOrderRequest request, CancellationToken ct = default);

    // POST /api/orders/{orderId}/cancel
    [Post("/api/orders/{orderId}/cancel")]
    Task<ApiResponse<OrderDto>> CancelOrderAsync(Guid orderId, [Body] CancelRequest request, CancellationToken ct = default);

    // POST /api/orders/{orderId}/items — добавить позицию в отправленный заказ (item-level OperationId)
    [Post("/api/orders/{orderId}/items")]
    Task<ApiResponse<OrderItemDto>> AddItemAsync(Guid orderId, [Body] AddOrderItemRequest request, CancellationToken ct = default);

    // PATCH /api/order-items/{itemId} — правка qty/course/seat/notes (только в Accepted)
    [Patch("/api/order-items/{itemId}")]
    Task<ApiResponse<OrderItemDto>> UpdateItemAsync(Guid itemId, [Body] UpdateOrderItemRequest request, CancellationToken ct = default);

    // POST /api/order-items/{itemId}/cancel
    [Post("/api/order-items/{itemId}/cancel")]
    Task<ApiResponse<OrderItemDto>> CancelItemAsync(Guid itemId, [Body] CancelRequest request, CancellationToken ct = default);

    // POST /api/order-items/{itemId}/status — Accepted → InProgress → Ready → Served
    [Post("/api/order-items/{itemId}/status")]
    Task<ApiResponse<OrderItemDto>> SetItemStatusAsync(
        Guid itemId, [Body] SetOrderItemStatusRequest request, CancellationToken ct = default);

    // POST /api/orders/{orderId}/status — Accepted → Cooking → Ready → Served → Paid
    [Post("/api/orders/{orderId}/status")]
    Task<ApiResponse<OrderDto>> SetOrderStatusAsync(
        Guid orderId, [Body] SetOrderStatusRequest request, CancellationToken ct = default);
}