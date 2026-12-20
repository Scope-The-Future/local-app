using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;
using Restaurant.Gateway.V1;
using Restaurant.Infrastructure.Persistence;
using Restaurant.Infrastructure.Persistence.Helpers;
using Restaurant.Server.Hubs;
using Restaurant.Server.Sync;
using System.Text.Json;
using System.Text.Json.Serialization;
using OutboxEvent = Restaurant.Domain.OutboxEvent;

namespace Restaurant.Server.Hubs;

public sealed class OrderHubNotifierWithSync : IOrderHubNotifier
{
    private readonly IOrderHubNotifier _inner;
    private readonly IServiceScopeFactory _scopes;
    private readonly GatewayConnection _ws;
    private readonly SyncState _state;
    private readonly ILogger<OrderHubNotifierWithSync> _log;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public OrderHubNotifierWithSync(
        IOrderHubNotifier inner,
        IServiceScopeFactory scopes,
        GatewayConnection ws,
        SyncState state,
        ILogger<OrderHubNotifierWithSync> log)
    {
        _inner = inner;
        _scopes = scopes;
        _ws = ws;
        _state = state;
        _log = log;
    }

    public async Task NotifyItemStatusChangedAsync(
        Guid orderId, Guid itemId,
        OrderItemStatus oldStatus, OrderItemStatus newStatus, DateTime atUtc,
        CancellationToken ct = default)
    {
        await _inner.NotifyItemStatusChangedAsync(orderId, itemId, oldStatus, newStatus, atUtc, ct);

        var data = new
        {
            order_id = orderId,
            item_id = itemId,
            old_status = EnumMapping.GetCode(oldStatus),
            new_status = EnumMapping.GetCode(newStatus),
            at = FormatUtc(atUtc)
        };
        await EnqueueOutboxAsync("order_item.status_changed", data, ct);
        await PushStatusChangedAsync(orderId, itemId, EnumMapping.GetCode(oldStatus), EnumMapping.GetCode(newStatus), atUtc, ct);
    }

    public async Task NotifyOrderStatusChangedAsync(
        Guid orderId,
        OrderStatus oldStatus, OrderStatus newStatus, DateTime atUtc,
        CancellationToken ct = default)
    {
        await _inner.NotifyOrderStatusChangedAsync(orderId, oldStatus, newStatus, atUtc, ct);

        var data = new
        {
            order_id = orderId,
            old_status = EnumMapping.GetCode(oldStatus),
            new_status = EnumMapping.GetCode(newStatus),
            at = FormatUtc(atUtc)
        };
        await EnqueueOutboxAsync("order.status_changed", data, ct);
        await PushStatusChangedAsync(orderId, null, EnumMapping.GetCode(oldStatus), EnumMapping.GetCode(newStatus), atUtc, ct);
    }

    public async Task NotifyOrderItemsAddedAsync(
        Guid orderId, IReadOnlyList<OrderItemDto> addedItems, decimal totalAmount, DateTime atUtc,
        CancellationToken ct = default)
    {
        await _inner.NotifyOrderItemsAddedAsync(orderId, addedItems, totalAmount, atUtc, ct);

        // Добавление позиций — не статус, но важно для облака (аналитика/чек). Только outbox.
        var data = new
        {
            order_id = orderId,
            item_ids = addedItems.Select(i => i.OrderItemId).ToArray(),
            total_amount = totalAmount,
            at = FormatUtc(atUtc)
        };
        await EnqueueOutboxAsync("order.items_added", data, ct);
    }

    public async Task NotifyOrderCreatedAsync(
        Guid orderId, OrderDto order, DateTime atUtc,
        CancellationToken ct = default)
    {
        await _inner.NotifyOrderCreatedAsync(orderId, order, atUtc, ct);

        var data = new
        {
            order_id = orderId,
            source = EnumMapping.GetCode(order.Source),
            status = EnumMapping.GetCode(order.Status),
            total_amount = order.TotalAmount,
            at = FormatUtc(atUtc)
        };
        await EnqueueOutboxAsync("order.created", data, ct);
    }

    public async Task NotifyOrderCancelledAsync(
        Guid orderId, OrderDto order, string? reason, DateTime atUtc,
        CancellationToken ct = default)
    {
        await _inner.NotifyOrderCancelledAsync(orderId, order, reason, atUtc, ct);

        var data = new
        {
            order_id = orderId,
            reason = reason,
            at = FormatUtc(atUtc)
        };
        await EnqueueOutboxAsync("order.cancelled", data, ct);

        // WS-push для отмены не делаем: oldStatus уже Cancelled (контроллер выставил до нотификации),
        // а отмена — не кухонная смена статуса. Доставку покрывает outbox.
    }

    // ---------- хелперы ----------

    private async Task EnqueueOutboxAsync(string type, object data, CancellationToken ct)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.OutboxEvents.Add(new OutboxEvent
            {
                OutboxEventId = Guid.CreateVersion7(),
                Type = type,
                DataJson = JsonSerializer.Serialize(data, Json),
                OccurredAt = DateTime.UtcNow,
                Status = OutboxStatus.Pending,
                Attempts = 0,
            });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to enqueue outbox event {Type}", type);
        }
    }

    // Статусы приходят уже как DbCode-строки: и OrderStatus, и OrderItemStatus дают одинаковые
    // коды ("accepted", "in_progress", "ready", "served", "cancelled"), поэтому один пуш-хелпер
    // годится и для заказа целиком, и для позиции.
    private async Task PushStatusChangedAsync(
        Guid orderId, Guid? itemId,
        string oldStatus, string newStatus, DateTime atUtc,
        CancellationToken ct)
    {
        var pointId = await LoadPointIdAsync(ct);
        if (pointId is null) return;

        var frame = new Frame
        {
            OrderStatusChanged = new OrderStatusChanged
            {
                EventId = Guid.CreateVersion7().ToString(),
                OrderId = orderId.ToString(),
                ItemId = itemId?.ToString() ?? "",
                OldStatus = oldStatus,
                NewStatus = newStatus,
                AtUnixMs = new DateTimeOffset(atUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                PointId = pointId.ToString()
            }
        };
        try { await _ws.SendFrameAsync(frame, ct); }
        catch (Exception ex) { _log.LogDebug(ex, "WS push OrderStatusChanged failed (outbox covers durability)"); }
    }

    private async Task<Guid?> LoadPointIdAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var p = await db.Points.AsNoTracking().FirstOrDefaultAsync(ct);
        return p?.PointId;
    }

    private static string FormatUtc(DateTime dt)
    {
        if (dt.Kind != DateTimeKind.Utc) dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
        return dt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
    }
}