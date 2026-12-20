using Google.Protobuf.WellKnownTypes;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Gateway.V1;
using Restaurant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Server.Sync;

public sealed class SyncRequestDispatcher
{
    private readonly LocalApi _api;
    private readonly GatewayConnection _ws;
    private readonly SyncState _state;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<SyncRequestDispatcher> _log;

    public SyncRequestDispatcher(
        LocalApi api,
        GatewayConnection ws,
        SyncState state,
        IServiceScopeFactory scopes,
        ILogger<SyncRequestDispatcher> log)
    {
        _api = api;
        _ws = ws;
        _state = state;
        _scopes = scopes;
        _log = log;
    }

    public async Task HandleAsync(Frame frame, CancellationToken ct)
    {
        switch (frame.BodyCase)
        {
            case Frame.BodyOneofCase.MenuRequest:
                await HandleMenuRequestAsync(frame.MenuRequest, ct);
                break;
            case Frame.BodyOneofCase.GetOrderStatus:
                await HandleGetOrderStatusAsync(frame.GetOrderStatus, ct);
                break;
            case Frame.BodyOneofCase.GetReservationStatus:
                await HandleGetReservationStatusAsync(frame.GetReservationStatus, ct);
                break;
            case Frame.BodyOneofCase.PlaceOnlineOrder:
                await HandlePlaceOnlineOrderAsync(frame.PlaceOnlineOrder, ct);
                break;
            case Frame.BodyOneofCase.PlaceReservation:
                await HandlePlaceReservationAsync(frame.PlaceReservation, ct);
                break;
            case Frame.BodyOneofCase.GetTablesAvailability:
                await HandleGetTablesAvailabilityAsync(frame.GetTablesAvailability, ct);
                break;
            case Frame.BodyOneofCase.OrderEvent:
                await HandleOrderEventAsync(frame.OrderEvent, ct);
                break;
            case Frame.BodyOneofCase.MasterdataBatch:
                await HandleMasterdataBatchAsync(frame.MasterdataBatch, ct);
                break;
            default:
                _log.LogDebug("Dispatcher: frame {Body} not a business request, ignored", frame.BodyCase);
                break;
        }
    }

    private async Task HandleMenuRequestAsync(MenuRequest req, CancellationToken ct)
    {
        if (!await AssertPointAsync(req.PointId, req.RequestId, "fetch_menu", ct)) return;

        var menu = await _api.GetMenuAsync(ct);
        if (menu is null)
        {
            await RespondAsync(req.RequestId, "fetch_menu", false, "not_found", "No active menu", null, ct);
            return;
        }

        // Отдаём MenuSnapshot (полный снимок) + BusinessResponse для корреляции по request_id.
        var payload = new Struct
        {
            Fields =
            {
                ["accepts_online_orders"] = Value.ForBool(true),
                ["menu"] = Value.ForStruct(ProtoJson.ToStruct(menu))
            }
        };
        try
        {
            await _ws.SendFrameAsync(new Frame
            {
                MenuSnapshot = new MenuSnapshot
                {
                    RequestId = req.RequestId,
                    PointId = req.PointId,
                    Version = (ulong)menu.Version,
                    Payload = ProtoJson.ToStruct(menu)
                }
            }, ct);
        }
        catch (Exception ex) { _log.LogDebug(ex, "MenuSnapshot send failed (will rely on BusinessResponse)"); }

        await RespondAsync(req.RequestId, "fetch_menu", true, null, null, payload, ct);
    }

    private async Task HandleGetOrderStatusAsync(GetOrderStatus req, CancellationToken ct)
    {
        // GetOrderStatus не несёт point_id (только order_id + guest_id) — сверку не делаем.
        if (!Guid.TryParse(req.OrderId, out var orderId))
        {
            await RespondAsync(req.RequestId, "fetch_order_status", false, "bad_request", "order_id is not a GUID", null, ct);
            return;
        }

        var order = await _api.GetOrderAsync(orderId, ct);
        if (order is null)
        {
            await RespondAsync(req.RequestId, "fetch_order_status", false, "not_found", "Order not found", null, ct);
            return;
        }
        await RespondAsync(req.RequestId, "fetch_order_status", true, null, null, ProtoJson.ToStruct(order), ct);
    }

    private async Task HandleGetReservationStatusAsync(GetReservationStatus req, CancellationToken ct)
    {
        if (!Guid.TryParse(req.ReservationId, out var reservationId))
        {
            await RespondAsync(req.RequestId, "fetch_reservation_status", false, "bad_request", "reservation_id is not a GUID", null, ct);
            return;
        }

        var r = await _api.GetReservationAsync(reservationId, ct);
        if (r is null)
        {
            await RespondAsync(req.RequestId, "fetch_reservation_status", false, "not_found", "Reservation not found", null, ct);
            return;
        }
        await RespondAsync(req.RequestId, "fetch_reservation_status", true, null, null, ProtoJson.ToStruct(r), ct);
    }

    private async Task HandlePlaceOnlineOrderAsync(PlaceOnlineOrder req, CancellationToken ct)
    {
        if (!await AssertPointAsync(req.PointId, req.RequestId, "create_order", ct)) return;

        var orderReq = ProtoJson.FromStruct<CreateOrderRequest>(req.Order);
        if (orderReq is null || orderReq.OperationId == Guid.Empty)
        {
            // idempotency_key как запасной OperationId
            if (orderReq is null) orderReq = new CreateOrderRequest(Guid.Empty, null, null, Array.Empty<CreateOrderItemRequest>());
            if (orderReq.OperationId == Guid.Empty && Guid.TryParse(req.IdempotencyKey, out var ik))
                orderReq = orderReq with { OperationId = ik };
        }
        if (orderReq is null || orderReq.OperationId == Guid.Empty)
        {
            await RespondAsync(req.RequestId, "create_order", false, "bad_request", "operation_id missing", null, ct);
            return;
        }

        var res = await _api.CreateOnlineOrderAsync(orderReq, ct);
        if (!res.Success)
            await RespondAsync(req.RequestId, "create_order", false, res.ErrorCode, res.Message, null, ct);
        else
            await RespondAsync(req.RequestId, "create_order", true, null, null, ProtoJson.ToStruct(res.Value), ct);
    }

    private async Task HandlePlaceReservationAsync(PlaceReservation req, CancellationToken ct)
    {
        if (!await AssertPointAsync(req.PointId, req.RequestId, "place_reservation", ct)) return;

        var rreq = ProtoJson.FromStruct<CreateReservationRequest>(req.Reservation);
        if (rreq is null || rreq.OperationId == Guid.Empty)
        {
            if (rreq is null) rreq = new CreateReservationRequest(Guid.Empty, DateTime.MinValue, 0);
            if (rreq.OperationId == Guid.Empty && Guid.TryParse(req.IdempotencyKey, out var ik))
                rreq = rreq with { OperationId = ik };
        }
        if (rreq is null || rreq.OperationId == Guid.Empty || rreq.StartsAt == DateTime.MinValue)
        {
            await RespondAsync(req.RequestId, "place_reservation", false, "bad_request",
                "operation_id and starts_at are required", null, ct);
            return;
        }

        // table_number может быть в payload; если нет — null (подбор стола не делаем в v1).
        var tableNumber = ExtractString(req.Reservation, "table_number");
        if (string.IsNullOrWhiteSpace(tableNumber))
        {
            await RespondAsync(req.RequestId, "place_reservation", false, "bad_request",
                "table_number is required", null, ct);
            return;
        }

        var res = await _api.ReserveAsync(tableNumber, rreq, ct);
        if (!res.Success)
            await RespondAsync(req.RequestId, "place_reservation", false, res.ErrorCode, res.Message, null, ct);
        else
            await RespondAsync(req.RequestId, "place_reservation", true, null, null, ProtoJson.ToStruct(res.Value), ct);
    }

    private async Task HandleGetTablesAvailabilityAsync(GetTablesAvailability req, CancellationToken ct)
    {
        if (!await AssertPointAsync(req.PointId, req.RequestId, "fetch_tables_availability", ct)) return;

        var from = DateTimeOffset.FromUnixTimeMilliseconds(req.FromUnixMs).UtcDateTime;
        var to = DateTimeOffset.FromUnixTimeMilliseconds(req.ToUnixMs).UtcDateTime;
        if (to <= from)
        {
            await RespondAsync(req.RequestId, "fetch_tables_availability", false, "bad_request",
                "to must be > from", null, ct);
            return;
        }

        var tables = await _api.ListTablesAsync(from, ct);

        // Для каждого стола — проверка пересечения на окно [from, to).
        var rows = new List<Value>();
        foreach (var t in tables)
        {
            if (req.GuestCount > 0 && t.Capacity < req.GuestCount) continue;

            var avail = await _api.CheckAvailabilityAsync(t.TableNumber, from, to, ct);
            rows.Add(Value.ForStruct(new Struct
            {
                Fields =
                {
                    ["table_number"] = Value.ForString(t.TableNumber),
                    ["capacity"] = Value.ForNumber(t.Capacity),
                    ["occupancy"] = Value.ForString(t.Occupancy.ToString().ToLowerInvariant()),
                    ["available"] = Value.ForBool(avail.Success && avail.Value?.Available == true),
                    ["conflict"] = avail.Value?.Conflict is null
                        ? Value.ForNull()
                        : Value.ForStruct(ProtoJson.ToStruct(avail.Value.Conflict))
                }
            }));
        }

        var payload = new Struct
        {
            Fields =
            {
                ["at"] = Value.ForString(from.ToString("yyyy-MM-ddTHH:mm:ssZ")),
                ["from"] = Value.ForString(from.ToString("yyyy-MM-ddTHH:mm:ssZ")),
                ["to"] = Value.ForString(to.ToString("yyyy-MM-ddTHH:mm:ssZ")),
                ["tables"] = Value.ForList(rows.ToArray())
            }
        };
        await RespondAsync(req.RequestId, "fetch_tables_availability", true, null, null, payload, ct);
    }
    private async Task HandleOrderEventAsync(OrderEvent ev, CancellationToken ct)
    {
        // В v1 — заглушка: принимаем все события заказа от шлюза (онлайн-оплата и т.п.).
        // Реальная обработка (обновление статуса заказа по событию из облака) — позже.
        _log.LogInformation("OrderEvent from gateway: type={Type} event_id={Id}", ev.EventType, ev.EventId);
        _state.IncIncomingApplied();

        await _ws.SendFrameAsync(new Frame
        {
            OrderEventAck = new OrderEventAck
            {
                EventId = ev.EventId,
                Accepted = true,
                ErrorCode = ""
            }
        }, ct);
    }
    private async Task HandleMasterdataBatchAsync(MasterdataBatch batch, CancellationToken ct)
    {
        // Заглушка применения: каждое обновление — accepted (дедупликация по update_id через IncomingUpdate).
        // Реальная обработка по kind (rights, master_data, миграции) — позже.
        var results = new List<MasterdataUpdateResult>();
        foreach (var u in batch.Updates)
        {
            _state.IncIncomingApplied();
            results.Add(new MasterdataUpdateResult
            {
                UpdateId = u.UpdateId,
                Status = MasterdataUpdateStatus.Applied,
                ErrorCode = ""
            });
        }

        await _ws.SendFrameAsync(new Frame
        {
            MasterdataBatchAck = new MasterdataBatchAck
            {
                BatchId = batch.BatchId,
                Results = { results }
            }
        }, ct);
    }
    private async Task<bool> AssertPointAsync(string reqPointId, string requestId, string operation, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(reqPointId)) return true; // некоторые запросы не несут point_id
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var point = await db.Points.AsNoTracking().FirstOrDefaultAsync(ct);
        if (point is null || point.PointId.ToString() != reqPointId)
        {
            _log.LogWarning("point_id mismatch: request={Req} local={Local}", reqPointId, point?.PointId);
            await RespondAsync(requestId, operation, false, "point_id_mismatch", "point_id does not match local point", null, ct);
            return false;
        }
        return true;
    }

    private async Task RespondAsync(
        string requestId, string operation, bool success,
        string? errorCode, string? message, Struct? payload, CancellationToken ct)
    {
        await _ws.SendFrameAsync(new Frame
        {
            BusinessResponse = new BusinessResponse
            {
                RequestId = requestId,
                Operation = operation,
                Success = success,
                ErrorCode = errorCode ?? "",
                Message = message ?? "",
                Payload = payload ?? new Struct()
            }
        }, ct);
    }

    private static string? ExtractString(Struct? s, string key)
    {
        if (s is null) return null;
        return s.Fields.TryGetValue(key, out var v) && v.KindCase == Value.KindOneofCase.StringValue
            ? v.StringValue : null;
    }
}