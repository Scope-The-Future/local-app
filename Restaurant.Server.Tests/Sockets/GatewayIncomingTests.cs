using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;
using Restaurant.Domain;
using Restaurant.Gateway.V1;
using Restaurant.Server.Sync;
using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Server.Tests.Sockets;

public sealed class GatewayIncomingTests
{
    private static async Task<(FakeGateway Gateway, SyncSocketSut Sut)> StartAsync()
    {
        var gateway = new FakeGateway();
        await gateway.StartAsync();
        var sut = new SyncSocketSut(gateway);
        await sut.StartAsync();
        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));
        return (gateway, sut);
    }

    private static Task<Frame> WaitAckAsync(FakeGateway gateway, string eventId,
        int matchIndex = 0, TimeSpan? timeout = null)
        => gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.OrderEventAck && f.OrderEventAck.EventId == eventId,
            timeout ?? TimeSpan.FromSeconds(15), matchIndex);

    private static Frame SendOrderEvent(FakeGateway gateway, SyncSocketSut sut, string eventId,
        string type, Guid? orderId, string? reason = null)
    {
        var payload = orderId is null
            ? new Struct()
            : ProtoJson.ToStruct(reason is null
                ? new { order_id = orderId }
                : new { order_id = orderId, reason });
        return SendOrderEventRaw(gateway, sut, eventId, type, payload);
    }

    /// <summary>Событие с произвольным payload (order.paid с items и т.п.).</summary>
    private static Frame SendOrderEventRaw(FakeGateway gateway, SyncSocketSut sut, string eventId,
        string type, Struct payload)
    {
        var frame = new Frame
        {
            OrderEvent = new OrderEvent
            {
                EventId = eventId,
                EventType = type,
                PointId = sut.PointId.ToString(),
                Payload = payload
            }
        };
        gateway.SendFrameAsync(frame).GetAwaiter().GetResult();
        return frame;
    }

    private static MasterdataBatchAck SendMasterdata(FakeGateway gateway, string batchId, params MasterdataUpdate[] updates)
    {
        var batch = new MasterdataBatch { BatchId = batchId };
        batch.Updates.AddRange(updates);
        gateway.SendFrameAsync(new Frame { MasterdataBatch = batch }).GetAwaiter().GetResult();
        return gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.MasterdataBatchAck && f.MasterdataBatchAck.BatchId == batchId,
            TimeSpan.FromSeconds(15)).GetAwaiter().GetResult().MasterdataBatchAck;
    }

    private static async Task<int> InboxCountAsync(SyncSocketSut sut, string kind, string status)
    {
        using var db = sut.NewDbContext();
        return await db.IncomingUpdates.AsNoTracking().CountAsync(x => x.Kind == kind && x.Status == status);
    }

    // OrderEvent: order_paid

    [Fact]
    public async Task OrderPaid_MarksOrderPaid_PushesStatusChanged_AndWritesInbox()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, stationId: 1, unitPrice: 350m, qty: 2);

        SendOrderEvent(gateway, sut, "evt-paid-1", "order_paid", order.OrderId);
        var ack = (await WaitAckAsync(gateway, "evt-paid-1")).OrderEventAck;

        Assert.True(ack.Accepted);
        Assert.Equal("", ack.ErrorCode);

        using (var db = sut.NewDbContext())
        {
            var paid = await db.Orders.AsNoTracking().SingleAsync(o => o.OrderId == order.OrderId);
            Assert.Equal(OrderStatus.Paid, paid.Status);
            Assert.NotNull(paid.ClosedAt);
        }

        // Облако узнало мгновенно: OrderStatusChanged (accepted -> paid) ушёл по WS,
        // плюс outbox-дубль и событие локальному хабу.
        var frame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.OrderStatusChanged && f.OrderStatusChanged.OrderId == order.OrderId.ToString(),
            TimeSpan.FromSeconds(15));
        Assert.Equal("accepted", frame.OrderStatusChanged.OldStatus);
        Assert.Equal("paid", frame.OrderStatusChanged.NewStatus);
        Assert.Single(sut.HubClient.StatusChanged);
        Assert.Contains(sut.OutboxRows(), r => r.Type == "order.status_changed" && r.DataJson.Contains("\"new_status\":\"paid\""));

        Assert.Equal(1, await InboxCountAsync(sut, InboxKinds.OrderEvent, IncomingStatus.Applied));
        Assert.True(sut.State.IncomingApplied >= 1);
    }

    [Fact]
    public async Task OrderPaid_SameEventIdTwice_DuplicateWithoutSecondPush()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, _) = sut.SeedOrderWithItem(TestIds.Coffee, stationId: 2, unitPrice: 150m, qty: 1);

        SendOrderEvent(gateway, sut, "evt-paid-2", "order_paid", order.OrderId);
        Assert.True((await WaitAckAsync(gateway, "evt-paid-2")).OrderEventAck.Accepted);

        // Ретрай шлюза того же события: accepted=true + duplicate, БЕЗ повторного пуша.
        SendOrderEvent(gateway, sut, "evt-paid-2", "order_paid", order.OrderId);
        var second = (await WaitAckAsync(gateway, "evt-paid-2", matchIndex: 1)).OrderEventAck;

        Assert.True(second.Accepted);
        Assert.Equal("duplicate", second.ErrorCode);

        await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.OrderStatusChanged, TimeSpan.FromSeconds(15));
        await Task.Delay(300);
        Assert.Single(gateway.Received, f => f.BodyCase == Frame.BodyOneofCase.OrderStatusChanged);
        // Ретрай не плодит inbox-строки: по-прежнему ровно одна applied-строка на ключ события.
        Assert.Equal(1, await InboxCountAsync(sut, InboxKinds.OrderEvent, IncomingStatus.Applied));
        Assert.Equal(0, await InboxCountAsync(sut, InboxKinds.OrderEvent, IncomingStatus.Duplicate));
        Assert.True(sut.State.IncomingDuplicate >= 1);
    }

    [Fact]
    public async Task OrderPaid_UnknownOrder_AckNotFound()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        SendOrderEvent(gateway, sut, "evt-paid-3", "order_paid", Guid.NewGuid());
        var ack = (await WaitAckAsync(gateway, "evt-paid-3")).OrderEventAck;

        Assert.False(ack.Accepted);
        Assert.StartsWith("not_found", ack.ErrorCode);
        Assert.True(sut.State.IncomingRejected >= 1);
    }

    [Fact]
    public async Task OrderPaid_CancelledOrder_AckConflict()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1, orderStatus: OrderStatus.Cancelled);

        SendOrderEvent(gateway, sut, "evt-paid-4", "order_paid", order.OrderId);
        var ack = (await WaitAckAsync(gateway, "evt-paid-4")).OrderEventAck;

        Assert.False(ack.Accepted);
        Assert.StartsWith("conflict", ack.ErrorCode);
    }

    [Fact]
    public async Task OrderEvent_UnsupportedType_IsRejected()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        SendOrderEvent(gateway, sut, "evt-5", "customer_left_review", Guid.NewGuid());
        var ack = (await WaitAckAsync(gateway, "evt-5")).OrderEventAck;

        Assert.False(ack.Accepted);
        Assert.Equal("unsupported_event_type", ack.ErrorCode);
        Assert.True(sut.State.IncomingRejected >= 1);
    }

    // OrderEvent: order_cancelled

    [Fact]
    public async Task OrderCancelled_CancelsOrderAndItems_WithNotifications()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, item) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 2);

        SendOrderEvent(gateway, sut, "evt-cancel-1", "order_cancelled", order.OrderId, reason: "гость передумал");
        var ack = (await WaitAckAsync(gateway, "evt-cancel-1")).OrderEventAck;

        Assert.True(ack.Accepted);

        using (var db = sut.NewDbContext())
        {
            var cancelled = await db.Orders.AsNoTracking()
                .Include(o => o.Items)
                .SingleAsync(o => o.OrderId == order.OrderId);
            Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
            Assert.Equal("гость передумал", cancelled.CancelReason);
            Assert.All(cancelled.Items, i => Assert.Equal(OrderItemStatus.Cancelled, i.Status));
            Assert.Equal(0m, cancelled.TotalAmount);
        }

        // Локальный хаб получил отмену; outbox-дубль в облако.
        Assert.Single(sut.HubClient.Cancelled);
        Assert.Contains(sut.OutboxRows(), r => r.Type == "order.cancelled");
        Assert.Equal(1, await InboxCountAsync(sut, InboxKinds.OrderEvent, IncomingStatus.Applied));
    }

    [Fact]
    public async Task OrderCancelled_Retry_AckDuplicate()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, _) = sut.SeedOrderWithItem(TestIds.Coffee, 2, 150m, 1);

        SendOrderEvent(gateway, sut, "evt-cancel-2", "order_cancelled", order.OrderId);
        Assert.True((await WaitAckAsync(gateway, "evt-cancel-2")).OrderEventAck.Accepted);

        SendOrderEvent(gateway, sut, "evt-cancel-2", "order_cancelled", order.OrderId);
        var retry = (await WaitAckAsync(gateway, "evt-cancel-2", matchIndex: 1)).OrderEventAck;

        Assert.True(retry.Accepted);
        Assert.Equal("duplicate", retry.ErrorCode);
        Assert.Single(sut.HubClient.Cancelled);
    }

    // MasterdataBatch

    [Fact]
    public async Task Masterdata_StopListAdd_WritesStopListAndInbox()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var ack = SendMasterdata(gateway, "batch-1",
            new MasterdataUpdate
            {
                UpdateId = 101,
                Kind = "stop_list",
                Payload = ProtoJson.ToStruct(new { action = "add", menu_item_id = TestIds.Coffee, reason = "нет зёрен" })
            });

        var r = Assert.Single(ack.Results);
        Assert.Equal(101ul, r.UpdateId);
        Assert.Equal(MasterdataUpdateStatus.Applied, r.Status);

        using var db = sut.NewDbContext();
        var row = await db.StopList.AsNoTracking().SingleOrDefaultAsync(s => s.MenuItemId == TestIds.Coffee);
        Assert.NotNull(row);
        Assert.Equal("нет зёрен", row!.Reason);

        Assert.Equal(1, await InboxCountAsync(sut, InboxKinds.Masterdata, IncomingStatus.Applied));
        Assert.True(sut.State.IncomingApplied >= 1);
    }

    [Fact]
    public async Task Masterdata_StopListRemove_DeletesRow_AndDuplicateAddDoesNotResurrect()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        SendMasterdata(gateway, "b-add",
            new MasterdataUpdate
            {
                UpdateId = 201,
                Kind = "stop_list",
                Payload = ProtoJson.ToStruct(new { action = "add", menu_item_id = TestIds.Coffee })
            });

        var ack = SendMasterdata(gateway, "b-remove",
            new MasterdataUpdate
            {
                UpdateId = 202,
                Kind = "stop_list",
                Payload = ProtoJson.ToStruct(new { action = "remove", menu_item_id = TestIds.Coffee })
            });
        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[0].Status);

        using (var db = sut.NewDbContext())
            Assert.Null(await db.StopList.AsNoTracking().SingleOrDefaultAsync(s => s.MenuItemId == TestIds.Coffee));

        // Ретрай УЖЕ применённого add (тот же update_id 201) => Duplicate, строка НЕ воскрешается.
        var dup = SendMasterdata(gateway, "b-dup",
            new MasterdataUpdate
            {
                UpdateId = 201,
                Kind = "stop_list",
                Payload = ProtoJson.ToStruct(new { action = "add", menu_item_id = TestIds.Coffee })
            });
        Assert.Equal(MasterdataUpdateStatus.Duplicate, dup.Results[0].Status);

        using (var db = sut.NewDbContext())
            Assert.Null(await db.StopList.AsNoTracking().SingleOrDefaultAsync(s => s.MenuItemId == TestIds.Coffee));
        Assert.True(sut.State.IncomingDuplicate >= 1);
    }

    [Fact]
    public async Task Masterdata_Price_SetsMenuOverrideLocalPrice()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var ack = SendMasterdata(gateway, "b-price",
            new MasterdataUpdate
            {
                UpdateId = 301,
                Kind = "price",
                Payload = ProtoJson.ToStruct(new { menu_item_id = TestIds.Borsch, local_price = 299.5m })
            });

        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[0].Status);

        using var db = sut.NewDbContext();
        var ov = await db.MenuOverrides.AsNoTracking().SingleAsync(o => o.DishId == TestIds.Borsch);
        Assert.Equal(299.5m, ov.LocalPrice);
        Assert.True(ov.IsAvailable);
    }

    [Fact]
    public async Task Masterdata_Availability_SetsMenuOverrideUnavailable()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var ack = SendMasterdata(gateway, "b-avail",
            new MasterdataUpdate
            {
                UpdateId = 401,
                Kind = "availability",
                Payload = ProtoJson.ToStruct(new { menu_item_id = TestIds.Coffee, is_available = false })
            });

        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[0].Status);

        using var db = sut.NewDbContext();
        var ov = await db.MenuOverrides.AsNoTracking().SingleAsync(o => o.DishId == TestIds.Coffee);
        Assert.False(ov.IsAvailable);
    }

    [Fact]
    public async Task Masterdata_UnsupportedKind_IsRejected()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var ack = SendMasterdata(gateway, "b-taxes",
            new MasterdataUpdate
            {
                UpdateId = 501,
                Kind = "taxes",     // rights теперь no-op (см. тест ниже) — берём вид, которого нет в контракте
                Payload = ProtoJson.ToStruct(new { vat = 20 })
            });

        Assert.Equal(MasterdataUpdateStatus.Rejected, ack.Results[0].Status);
        Assert.Equal("unsupported_kind", ack.Results[0].ErrorCode);
        Assert.True(sut.State.IncomingRejected >= 1);
    }

    // master_data / rights (реальные kind из Fleet Sync ingest_masterdata)

    [Fact]
    public async Task Masterdata_RightsKind_AcknowledgedAsAppliedNoOp()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // rights — домена на точке нет (identity в облаке); раньше rejected → Fleet Sync
        // помечал failed НАВСЕГДА и рассылка прав «зависала». Теперь applied (no-op).
        var ack = SendMasterdata(gateway, "b-rights",
            new MasterdataUpdate
            {
                UpdateId = 551,
                Kind = "rights",
                Payload = ProtoJson.ToStruct(new { user_id = "u1", role = "admin" })
            });

        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[0].Status);
        // no-op: ни inbox-строки, ни изменений данных (в сидах уже 1 стоп-лист и 1 override)
        Assert.Equal(0, await InboxCountAsync(sut, InboxKinds.Masterdata, IncomingStatus.Applied));
        using (var db = sut.NewDbContext())
        {
            Assert.Equal(1, await db.StopList.AsNoTracking().CountAsync());
            Assert.Equal(1, await db.MenuOverrides.AsNoTracking().CountAsync());
        }
        Assert.True(sut.State.IncomingApplied >= 1);
    }

    [Fact]
    public async Task Masterdata_MasterDataKind_UnwrapsNestedStopList()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // Формат издателя: {kind: "stop_list", payload: {...бизнес-поля}}
        var ack = SendMasterdata(gateway, "b-md-1",
            new MasterdataUpdate
            {
                UpdateId = 561,
                Kind = "master_data",
                Payload = ProtoJson.ToStruct(new
                {
                    kind = "stop_list",
                    payload = new { action = "add", menu_item_id = TestIds.Coffee, reason = "нет зёрен" }
                })
            });

        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[0].Status);
        using var db = sut.NewDbContext();
        var row = await db.StopList.AsNoTracking().SingleOrDefaultAsync(s => s.MenuItemId == TestIds.Coffee);
        Assert.NotNull(row);
        Assert.Equal("нет зёрен", row!.Reason);
        Assert.Equal(1, await InboxCountAsync(sut, InboxKinds.Masterdata, IncomingStatus.Applied));
    }

    [Fact]
    public async Task Masterdata_MasterDataKind_InlinePayload_DetectedByKeys()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // Без kind вовсе: вид по ключам (local_price → price)
        var ack = SendMasterdata(gateway, "b-md-2",
            new MasterdataUpdate
            {
                UpdateId = 562,
                Kind = "master_data",
                Payload = ProtoJson.ToStruct(new { menu_item_id = TestIds.Borsch, local_price = 299.5m })
            });

        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[0].Status);
        using var db = sut.NewDbContext();
        var ov = await db.MenuOverrides.AsNoTracking().SingleAsync(o => o.DishId == TestIds.Borsch);
        Assert.Equal(299.5m, ov.LocalPrice);
    }

    [Fact]
    public async Task Masterdata_MasterDataKind_DeepWrapper_NestedKindInsidePayload()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // Двойная обёртка: {kind: master_data, payload: {kind: price, payload: {...}}}
        var ack = SendMasterdata(gateway, "b-md-3",
            new MasterdataUpdate
            {
                UpdateId = 563,
                Kind = "master_data",
                Payload = ProtoJson.ToStruct(new
                {
                    kind = "master_data",
                    payload = new
                    {
                        kind = "price",
                        payload = new { menu_item_id = TestIds.Coffee, local_price = 199m }
                    }
                })
            });

        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[0].Status);
        using var db = sut.NewDbContext();
        var ov = await db.MenuOverrides.AsNoTracking().SingleAsync(o => o.DishId == TestIds.Coffee);
        Assert.Equal(199m, ov.LocalPrice);
    }

    [Fact]
    public async Task Masterdata_MasterDataKind_UnrecognizedPayload_RejectedWithBadPayload()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // Не распознали содержимое — честный bad_payload (Fleet Sync пометит failed, но не зависнет)
        var ack = SendMasterdata(gateway, "b-md-4",
            new MasterdataUpdate
            {
                UpdateId = 564,
                Kind = "master_data",
                Payload = ProtoJson.ToStruct(new { foo = "bar" })
            });

        Assert.Equal(MasterdataUpdateStatus.Rejected, ack.Results[0].Status);
        Assert.Equal("bad_payload", ack.Results[0].ErrorCode);
    }

    [Fact]
    public async Task Masterdata_BadPayload_IsRejectedWithBadPayload()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var ack = SendMasterdata(gateway, "b-bad",
            new MasterdataUpdate
            {
                UpdateId = 601,
                Kind = "stop_list",
                Payload = ProtoJson.ToStruct(new { action = "add" })
            });   // нет menu_item_id

        Assert.Equal(MasterdataUpdateStatus.Rejected, ack.Results[0].Status);
        Assert.Equal("bad_payload", ack.Results[0].ErrorCode);
    }

    [Fact]
    public async Task Masterdata_MixedBatch_ResultsPerUpdate()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var ack = SendMasterdata(gateway, "b-mix",
            new MasterdataUpdate
            {
                UpdateId = 701,
                Kind = "stop_list",
                Payload = ProtoJson.ToStruct(new { action = "add", menu_item_id = TestIds.Borsch, reason = "закончился" })
            },
            new MasterdataUpdate
            {
                UpdateId = 702,
                Kind = "availability",
                Payload = ProtoJson.ToStruct(new { menu_item_id = TestIds.Unavailable, is_available = true })
            },
            new MasterdataUpdate { UpdateId = 703, Kind = "master_data", Payload = ProtoJson.ToStruct(new { foo = "bar" }) });

        Assert.Equal(3, ack.Results.Count);
        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[0].Status);
        Assert.Equal(MasterdataUpdateStatus.Applied, ack.Results[1].Status);
        Assert.Equal(MasterdataUpdateStatus.Rejected, ack.Results[2].Status);

        // 702 вернул доступность равиоли (сид выключил их через MenuOverride).
        using var db = sut.NewDbContext();
        var ov = await db.MenuOverrides.AsNoTracking().SingleAsync(o => o.DishId == TestIds.Unavailable);
        Assert.True(ov.IsAvailable);
    }


    // order_paid: восстановительные пути (облако не кладёт заказ на точку / не шлёт operation_id)

    private static Struct PaidPayload(Guid orderId, Guid? operationId, string? tableNumber,
        (Guid DishId, int Qty)[] items)
        => ProtoJson.ToStruct(new
        {
            order_id = orderId,
            operation_id = operationId,
            table_number = tableNumber,
            covers = (short?)2,
            created_at = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            total = 700m,
            payment_status = "paid",
            items = items.Select(i => new
            {
                dish_id = i.DishId,
                quantity = i.Qty,
                unit_price = 350m,
                course = (short?)1,
                seat = (short?)null,
                notes = (string?)null
            }).ToArray()
        });

    [Fact]
    public async Task OrderPaid_UnknownOrder_WithItems_CreatesPaidOnlineOrderFromPayload()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var cloudOrderId = Guid.NewGuid();
        SendOrderEventRaw(gateway, sut, "evt-fb-1", "order_paid",
            PaidPayload(cloudOrderId, operationId: null, tableNumber: "5",
                new[] { (TestIds.Borsch, 2) }));
        var ack = (await WaitAckAsync(gateway, "evt-fb-1")).OrderEventAck;

        // Событие принято: заказ создан из payload (облако не вызывал place_online_order —
        // отчёт, п.1; гость уже оплатил, кухня должна увидеть позиции).
        Assert.True(ack.Accepted);
        Assert.Equal("", ack.ErrorCode);

        using (var db = sut.NewDbContext())
        {
            var order = await db.Orders.AsNoTracking().Include(o => o.Items)
                .SingleAsync(o => o.OperationId == cloudOrderId);
            Assert.Equal(OrderSource.Online, order.Source);
            Assert.Equal(OrderStatus.Paid, order.Status);          // оплачен сразу (семантика события)
            Assert.NotNull(order.ClosedAt);
            Assert.Equal(TestIds.Table5, order.TableId);   // table_number "5" из payload
            Assert.Equal((short)2, order.Covers);
            Assert.Single(order.Items);
            Assert.Equal(TestIds.Borsch, order.Items[0].MenuItemId);
            Assert.Equal(2, order.Items[0].Qty);
            Assert.Equal(700m, order.TotalAmount);
        }

        // Кухня увидела заказ (Created) и облако — закрытие (accepted -> paid).
        Assert.Single(sut.HubClient.Created);
        Assert.Contains(sut.OutboxRows(), r => r.Type == "order.created");
        Assert.Contains(sut.OutboxRows(), r => r.Type == "order.status_changed"
            && r.DataJson.Contains("\"new_status\":\"paid\""));
        Assert.True(sut.State.IncomingApplied >= 1);
    }

    [Fact]
    public async Task OrderPaid_FallbackCreatedOrder_RetrySameEvent_IsDuplicate()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var cloudOrderId = Guid.NewGuid();
        SendOrderEventRaw(gateway, sut, "evt-fb-2", "order_paid",
            PaidPayload(cloudOrderId, null, "5", new[] { (TestIds.Coffee, 1) }));
        Assert.True((await WaitAckAsync(gateway, "evt-fb-2")).OrderEventAck.Accepted);

        // Ретрай того же события: duplicate, заказ не дублируется (OperationId = облачный order_id).
        SendOrderEventRaw(gateway, sut, "evt-fb-2", "order_paid",
            PaidPayload(cloudOrderId, null, "5", new[] { (TestIds.Coffee, 1) }));
        var retry = (await WaitAckAsync(gateway, "evt-fb-2", matchIndex: 1)).OrderEventAck;
        Assert.True(retry.Accepted);
        Assert.Equal("duplicate", retry.ErrorCode);

        using (var db = sut.NewDbContext())
            Assert.Equal(1, db.Orders.AsNoTracking().Count(o => o.OperationId == cloudOrderId));
        Assert.Single(sut.HubClient.Created);
    }

    [Fact]
    public async Task OrderPaid_PayloadOperationId_FindsLocallyCreatedOrder()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // Заказ создан на точке (place_online_order) с operation_id сайта; облако платит
        // и (после облачного фикса — одна строка в _add_paid_outbox) прикладывает operation_id.
        var (order, _) = sut.SeedOrderWithItem(TestIds.Borsch, 1, 350m, 1);

        SendOrderEventRaw(gateway, sut, "evt-op-1", "order_paid",
            PaidPayload(Guid.NewGuid(), operationId: order.OperationId, "5", new[] { (TestIds.Borsch, 1) }));
        var ack = (await WaitAckAsync(gateway, "evt-op-1")).OrderEventAck;

        Assert.True(ack.Accepted);
        using (var db = sut.NewDbContext())
        {
            var paid = await db.Orders.AsNoTracking().SingleAsync(o => o.OrderId == order.OrderId);
            Assert.Equal(OrderStatus.Paid, paid.Status);
        }
    }

    [Fact]
    public async Task OrderCancelled_AfterFallbackCreatedPaidOrder_AckConflict()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // Заказ создан восстановительным путём (OperationId = облачный order_id); гость
        // отменяет ПОСЛЕ оплаты — отмена должна найти заказ по OperationId и честно отказать.
        var cloudOrderId = Guid.NewGuid();
        SendOrderEventRaw(gateway, sut, "evt-fb-3", "order_paid",
            PaidPayload(cloudOrderId, null, "5", new[] { (TestIds.Borsch, 1) }));
        Assert.True((await WaitAckAsync(gateway, "evt-fb-3")).OrderEventAck.Accepted);

        SendOrderEvent(gateway, sut, "evt-fb-3c", "order_cancelled", cloudOrderId, reason: "гость передумал");
        var ack = (await WaitAckAsync(gateway, "evt-fb-3c")).OrderEventAck;

        Assert.False(ack.Accepted);
        Assert.StartsWith("conflict", ack.ErrorCode);   // оплаченный заказ не отменяется
    }

}
