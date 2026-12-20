using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;
using Restaurant.Contracts.Bookings.DTO;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Gateway.V1;
using Restaurant.Infrastructure.Persistence;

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
            case Frame.BodyOneofCase.CancelReservation:
                await HandleCancelReservationAsync(frame.CancelReservation, ct);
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

    // Запросы

    private async Task HandleMenuRequestAsync(MenuRequest req, CancellationToken ct)
    {
        if (!await AssertPointAsync(req.PointId, req.RequestId, "fetch_menu", ct)) return;

        var menu = await _api.GetMenuAsync(ct);
        if (menu is null)
        {
            await RespondAsync(req.RequestId, "fetch_menu", false, "not_found", "No active menu", null, ct);
            return;
        }

        // MenuSnapshot: шлюз кладёт снимок в menu-service (PUT /internal/v1/points/{id}/menu).
        // Контракт из gateway_ws.proto: payload = { accepts_online_orders: bool, items: [...] };
        // шлюз валидирует payload.items как список — голый MenuDto он отвергает (invalid_body),
        // и в menu-service ничего не ложится.
        try
        {
            await _ws.SendFrameAsync(new Frame
            {
                MenuSnapshot = new MenuSnapshot
                {
                    RequestId = req.RequestId,
                    PointId = req.PointId,
                    Version = (ulong)menu.Version,
                    Payload = ProtoJson.ToStruct(new
                    {
                        accepts_online_orders = true,
                        items = menu.Dishes ?? Array.Empty<DishFullDto>()
                    })
                }
            }, ct);
        }
        catch (Exception ex) { _log.LogWarning(ex, "MenuSnapshot send failed (will rely on BusinessResponse)"); }

        // BusinessResponse — коррелированный ответ по request_id (шлюз ждёт его для HTTP-вызывателя).
        var payload = new Struct
        {
            Fields =
            {
                ["accepts_online_orders"] = Value.ForBool(true),
                ["menu"] = Value.ForStruct(ProtoJson.ToStruct(menu))
            }
        };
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

        try
        {
            var res = await _api.ReserveForGatewayAsync(tableNumber, rreq, ct);
            if (!res.Success)
            {
                await RespondAsync(req.RequestId, "place_reservation", false, res.ErrorCode, res.Message, null, ct);
                return;
            }

            // Шлюз/сайт узнаёт о брони сразу: ReservationStatusChanged (создана -> confirmed).
            await PushReservationStatusChangedAsync(
                res.Value!.ReservationId, tableNumber, oldStatus: "", newStatus: "confirmed",
                reason: null, atUtc: DateTime.UtcNow, ct);

            await RespondAsync(req.RequestId, "place_reservation", true, null, null,
                ProtoJson.ToStruct(res.Value), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogError(ex, "place_reservation failed");
            await RespondAsync(req.RequestId, "place_reservation", false, "internal",
                "Internal error while placing reservation", null, ct);
        }
    }

    // Отмена брони с сайта (CancelReservation)

    private async Task HandleCancelReservationAsync(CancelReservation req, CancellationToken ct)
    {
        if (!await AssertPointAsync(req.PointId, req.RequestId, "cancel_reservation", ct)) return;

        if (!Guid.TryParse(req.ReservationId, out var reservationId))
        {
            await RespondAsync(req.RequestId, "cancel_reservation", false, "bad_request",
                "reservation_id is not a GUID", null, ct);
            return;
        }

        try
        {
            var res = await _api.CancelReservationForGatewayAsync(reservationId, req.Reason, ct);
            if (!res.Success)
            {
                await RespondAsync(req.RequestId, "cancel_reservation", false, res.ErrorCode, res.Message, null, ct);
                return;
            }

            // Сайт узнаёт об отмене сразу (дубль outbox-события идёт через декоратор нотификатора).
            await PushReservationStatusChangedAsync(
                reservationId, res.Value!.TableNumber ?? "",
                oldStatus: res.Message ?? "confirmed", newStatus: "cancelled",
                reason: req.Reason, atUtc: DateTime.UtcNow, ct);

            await RespondAsync(req.RequestId, "cancel_reservation", true, null, null,
                ProtoJson.ToStruct(res.Value), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogError(ex, "cancel_reservation failed");
            await RespondAsync(req.RequestId, "cancel_reservation", false, "internal",
                "Internal error while cancelling reservation", null, ct);
        }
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

        try
        {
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
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Запрос НЕ должен остаться без ответа — иначе шлюз повиснет на таймауте.
            _log.LogError(ex, "fetch_tables_availability failed");
            await RespondAsync(req.RequestId, "fetch_tables_availability", false, "internal",
                "Internal error while fetching tables availability", null, ct);
        }
    }

    // OrderEvent (шлюз -> точка): реальные события заказа

    private async Task HandleOrderEventAsync(OrderEvent ev, CancellationToken ct)
    {
        // point_id обязателен: событие чужой точки не применяем.
        if (!string.IsNullOrEmpty(ev.PointId) && !await PointMatchesAsync(ev.PointId, ct))
        {
            _log.LogWarning("OrderEvent point_id mismatch: event={Id}", ev.EventId);
            _state.IncIncomingRejected();
            await AckOrderEventAsync(ev.EventId, accepted: false, "point_id_mismatch", ct);
            return;
        }

        // Идемпотентность: стабильный dedupe-ключ из строкового event_id шлюза.
        var dedupeId = LocalApi.StableDedupeId(ev.EventId);

        try
        {
            switch (ev.EventType)
            {
                case "order_paid":
                    {
                        var orderId = ExtractGuid(ev.Payload, "order_id");
                        if (orderId is null)
                        {
                            _state.IncIncomingRejected();
                            await AckOrderEventAsync(ev.EventId, false, "bad_request:order_id missing", ct);
                            return;
                        }
                        var res = await _api.ApplyOrderPaidAsync(orderId.Value, dedupeId, ct);
                        await AckOrderEventAsync(ev.EventId,
                            res.ErrorCode is null or "duplicate",
                            res.ErrorCode is null ? "" : res.ErrorCode!, ct);
                        if (res.ErrorCode == "duplicate") _state.IncIncomingDuplicate();
                        else if (res.ErrorCode is null) _state.IncIncomingApplied();
                        else _state.IncIncomingRejected();
                        return;
                    }

                case "order_cancelled":
                    {
                        var orderId = ExtractGuid(ev.Payload, "order_id");
                        if (orderId is null)
                        {
                            _state.IncIncomingRejected();
                            await AckOrderEventAsync(ev.EventId, false, "bad_request:order_id missing", ct);
                            return;
                        }
                        var reason = ExtractString(ev.Payload, "reason");
                        var res = await _api.CancelOrderForGatewayAsync(orderId.Value, reason, dedupeId, ct);
                        await AckOrderEventAsync(ev.EventId,
                            res.ErrorCode is null or "duplicate",
                            res.ErrorCode is null ? "" : res.ErrorCode!, ct);
                        if (res.ErrorCode == "duplicate") _state.IncIncomingDuplicate();
                        else if (res.ErrorCode is null) _state.IncIncomingApplied();
                        else _state.IncIncomingRejected();
                        return;
                    }

                default:
                    // Unknown event types НЕ применяем и НЕ подтверждаем — шлюз должен перестать
                    // слать их этой точке (или прислать поддерживаемый тип).
                    _log.LogWarning("OrderEvent unsupported type={Type} event_id={Id}", ev.EventType, ev.EventId);
                    _state.IncIncomingRejected();
                    await AckOrderEventAsync(ev.EventId, false, "unsupported_event_type", ct);
                    return;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Событие обязано получить ответ ЛЮБОЙ ценой — иначе шлюз будет ретраить вечно.
            _log.LogError(ex, "OrderEvent {Id} processing failed", ev.EventId);
            _state.IncIncomingRejected();
            await AckOrderEventAsync(ev.EventId, false, "internal", ct);
        }
    }

    private async Task AckOrderEventAsync(string eventId, bool accepted, string errorCode, CancellationToken ct)
    {
        await _ws.SendFrameAsync(new Frame
        {
            OrderEventAck = new OrderEventAck
            {
                EventId = eventId,
                Accepted = accepted,
                ErrorCode = errorCode ?? ""
            }
        }, ct);
    }

    // MasterdataBatch (шлюз -> точка): реальные обновления

    private async Task HandleMasterdataBatchAsync(MasterdataBatch batch, CancellationToken ct)
    {
        var results = new List<MasterdataUpdateResult>();

        foreach (var u in batch.Updates)
        {
            var result = await ApplyMasterdataUpdateAsync(u, ct);
            results.Add(result);
            switch (result.Status)
            {
                case MasterdataUpdateStatus.Applied: _state.IncIncomingApplied(); break;
                case MasterdataUpdateStatus.Duplicate: _state.IncIncomingDuplicate(); break;
                default: _state.IncIncomingRejected(); break;
            }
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

    /// <summary>
    /// Одно мастер-обновление. Поддерживаемые kind: stop_list (add/remove), price, availability.
    /// kind rights/master_data — доменных сущностей на точке нет, честно отклоняем
    /// (шлюз перешлёт на те точки, где есть; здесь это не «заглушка», а контракт видов).
    /// Дубль update_id (inbox) => Duplicate; битый payload => Rejected.
    /// </summary>
    private async Task<MasterdataUpdateResult> ApplyMasterdataUpdateAsync(MasterdataUpdate u, CancellationToken ct)
    {
        try
        {
            var updateId = checked((long)u.UpdateId);

            switch (u.Kind)
            {
                case "stop_list":
                    {
                        var menuItemId = ExtractGuid(u.Payload, "menu_item_id");
                        var action = ExtractString(u.Payload, "action") ?? "add";
                        if (menuItemId is null || (action != "add" && action != "remove"))
                            return RejectUpdate(u, "bad_payload", "menu_item_id (GUID) and action (add|remove) are required");
                        var reason = ExtractString(u.Payload, "reason");

                        var res = await _api.ApplyStopListUpdateAsync(menuItemId.Value, reason, action == "add", updateId, ct);
                        return FromOpResult(u, res);
                    }

                case "price":
                    {
                        var menuItemId = ExtractGuid(u.Payload, "menu_item_id");
                        if (menuItemId is null)
                            return RejectUpdate(u, "bad_payload", "menu_item_id (GUID) is required");
                        var price = ExtractDecimal(u.Payload, "local_price");

                        var res = await _api.ApplyPriceOverrideAsync(menuItemId.Value, price, updateId, ct);
                        return FromOpResult(u, res);
                    }

                case "availability":
                    {
                        var menuItemId = ExtractGuid(u.Payload, "menu_item_id");
                        if (menuItemId is null || !ExtractBool(u.Payload, "is_available", out var isAvailable))
                            return RejectUpdate(u, "bad_payload", "menu_item_id (GUID) and is_available (bool) are required");

                        var res = await _api.ApplyAvailabilityOverrideAsync(menuItemId.Value, isAvailable, updateId, ct);
                        return FromOpResult(u, res);
                    }

                default:
                    _log.LogWarning("MasterdataUpdate unsupported kind={Kind} update_id={Id}", u.Kind, u.UpdateId);
                    return RejectUpdate(u, "unsupported_kind", $"kind '{u.Kind}' is not applied on this point");
            }
        }
        catch (OverflowException)
        {
            return RejectUpdate(u, "bad_payload", "update_id exceeds int64");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _log.LogError(ex, "MasterdataUpdate {Id} failed", u.UpdateId);
            return RejectUpdate(u, "internal", "apply failed");
        }
    }

    private static MasterdataUpdateResult FromOpResult(MasterdataUpdate u, OpResult res) => res.ErrorCode switch
    {
        null => new MasterdataUpdateResult { UpdateId = u.UpdateId, Status = MasterdataUpdateStatus.Applied, ErrorCode = "" },
        "duplicate" => new MasterdataUpdateResult { UpdateId = u.UpdateId, Status = MasterdataUpdateStatus.Duplicate, ErrorCode = "" },
        _ => new MasterdataUpdateResult { UpdateId = u.UpdateId, Status = MasterdataUpdateStatus.Rejected, ErrorCode = res.ErrorCode! }
    };

    private MasterdataUpdateResult RejectUpdate(MasterdataUpdate u, string code, string message)
    {
        _log.LogWarning("MasterdataUpdate rejected: update_id={Id} code={Code} msg={Msg}", u.UpdateId, code, message);
        return new MasterdataUpdateResult { UpdateId = u.UpdateId, Status = MasterdataUpdateStatus.Rejected, ErrorCode = code };
    }

    // хелперы

    /// <summary>Пуш шлюзу: статус брони изменился (создание/отмена через WS).</summary>
    private async Task PushReservationStatusChangedAsync(
        Guid reservationId, string tableNumber, string oldStatus, string newStatus,
        string? reason, DateTime atUtc, CancellationToken ct)
    {
        var pointId = await LoadPointIdAsync(ct);
        if (pointId is null) return;

        var frame = new Frame
        {
            ReservationStatusChanged = new ReservationStatusChanged
            {
                EventId = Guid.CreateVersion7().ToString(),
                ReservationId = reservationId.ToString(),
                TableNumber = tableNumber,
                OldStatus = oldStatus,
                NewStatus = newStatus,
                Reason = reason ?? "",
                AtUnixMs = new DateTimeOffset(atUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                PointId = pointId.ToString()
            }
        };
        try { await _ws.SendFrameAsync(frame, ct); }
        catch (Exception ex) { _log.LogDebug(ex, "WS push ReservationStatusChanged failed (outbox covers durability)"); }
    }

    private async Task<bool> PointMatchesAsync(string reqPointId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var point = await db.Points.AsNoTracking().FirstOrDefaultAsync(ct);
        return point is not null && point.PointId.ToString() == reqPointId;
    }

    private async Task<Guid?> LoadPointIdAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Points.AsNoTracking().Select(p => (Guid?)p.PointId).FirstOrDefaultAsync(ct);
    }

    private static Guid? ExtractGuid(Struct? s, string key)
    {
        if (s is null) return null;
        return s.Fields.TryGetValue(key, out var v)
            && v.KindCase == Value.KindOneofCase.StringValue
            && Guid.TryParse(v.StringValue, out var g)
            ? g : null;
    }

    private static decimal? ExtractDecimal(Struct? s, string key)
    {
        if (s is null) return null;
        if (!s.Fields.TryGetValue(key, out var v)) return null;
        return v.KindCase switch
        {
            Value.KindOneofCase.NumberValue => (decimal)v.NumberValue,
            Value.KindOneofCase.NullValue => null,      // local_price: null = вернуться к BasePrice
            _ => null
        };
    }

    private static bool ExtractBool(Struct? s, string key, out bool value)
    {
        value = default;
        if (s is null) return false;
        if (!s.Fields.TryGetValue(key, out var v) || v.KindCase != Value.KindOneofCase.BoolValue)
            return false;
        value = v.BoolValue;
        return true;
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