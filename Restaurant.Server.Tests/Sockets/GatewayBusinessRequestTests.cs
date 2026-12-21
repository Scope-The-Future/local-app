using Microsoft.EntityFrameworkCore;
using Restaurant.Domain;
using Restaurant.Gateway.V1;
using Restaurant.Server.Sync;

namespace Restaurant.Server.Tests.Sockets;

public sealed class GatewayBusinessRequestTests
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

    /// <summary>Дождаться BusinessResponse с нужным request_id и вернуть его.</summary>
    private static Task<Frame> WaitBusinessAsync(FakeGateway gateway, string requestId)
        => gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.BusinessResponse
                && f.BusinessResponse.RequestId == requestId,
            TimeSpan.FromSeconds(15));

    private static string Rid() => Guid.NewGuid().ToString("N");

    // ---------- MenuRequest ----------

    [Fact]
    public async Task MenuRequest_ReturnsMenuSnapshotAndBusinessResponse()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        sut.SeedMenu(version: 7);

        // Группа модификаторов «Сахар» + привязка к борщу — для modifier_options в снапшоте.
        SeedModifierGroup(sut, TestIds.Borsch, "Сахар", 10m);

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            MenuRequest = new MenuRequest { RequestId = rid, PointId = sut.PointId.ToString() }
        });

        // Сначала полный снимок меню (low-latency путь), затем коррелирующий BusinessResponse.
        var snapshot = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.MenuSnapshot && f.MenuSnapshot.RequestId == rid,
            TimeSpan.FromSeconds(15));
        Assert.Equal(7ul, snapshot.MenuSnapshot.Version);
        Assert.Equal(sut.PointId.ToString(), snapshot.MenuSnapshot.PointId);
        // Контракт снапшота (gateway_ws.proto): payload = { accepts_online_orders, items: [...] }.
        // Шлюз валидирует payload.items как список и кладёт снимок в menu-service.
        Assert.True(snapshot.MenuSnapshot.Payload.Fields["accepts_online_orders"].BoolValue);
        var items = snapshot.MenuSnapshot.Payload.Fields["items"].ListValue.Values;
        Assert.True(items.Count >= 4, "В снимке должны быть все 4 сеяных блюда");
        Assert.Contains(items, i =>
            i.StructValue.Fields["dish_id"].StringValue == TestIds.Borsch.ToString()
            && i.StructValue.Fields["name"].StringValue == "Борщ");

        // Точечный слой (menu-service: normalize_snapshot) — раньше снапшот уходил «голым»
        // каталогом: сайт видел всё доступным по базовым ценам.
        ById(items, TestIds.Borsch, out var borsch);
        Assert.True(borsch.Fields["is_available"].BoolValue);
        Assert.False(borsch.Fields["stop_list"].BoolValue);
        Assert.False(borsch.Fields.ContainsKey("local_price"));   // null не пишется (WhenWritingNull)

        ById(items, TestIds.Unavailable, out var ravioli);
        Assert.False(ravioli.Fields["is_available"].BoolValue);   // MenuOverride.IsAvailable=false

        ById(items, TestIds.Stopped, out var tea);
        Assert.True(tea.Fields["stop_list"].BoolValue);           // строка в StopList

        // modifier_options: группа, привязанная к борщу в этом тесте (сеем ниже)
        Assert.True(borsch.Fields["modifier_options"].ListValue.Values.Count == 1);
        var modifier = borsch.Fields["modifier_options"].ListValue.Values[0].StructValue.Fields;
        Assert.Equal("Сахар", modifier["name"].StringValue);
        Assert.Equal(10, (int)modifier["price_delta"].NumberValue);

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.True(br.Success);
        Assert.Equal("fetch_menu", br.Operation);
        Assert.True(br.Payload.Fields["accepts_online_orders"].BoolValue);
        Assert.True(br.Payload.Fields["menu"].StructValue.Fields["version"].NumberValue == 7);
    }

    [Fact]
    public async Task MenuRequest_EmptyCatalog_SkipsSnapshot_RespondsBusinessResponse()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        sut.SeedMenu(version: 3);

        // Меню есть, Approved-блюд нет: menu-service отвергает items=[] (invalid_menu) —
        // снапшот не отправляем вовсе, но BusinessResponse (для HTTP-вызывателя шлюза) шлём.
        using (var db = sut.NewDbContext())
        {
            var dishes = db.Dishes.ToList();
            db.Dishes.RemoveRange(dishes);
            await db.SaveChangesAsync();
        }

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            MenuRequest = new MenuRequest { RequestId = rid, PointId = sut.PointId.ToString() }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.True(br.Success);
        Assert.Equal("fetch_menu", br.Operation);
        await Task.Delay(300);
        Assert.False(gateway.Received.Any(f => f.BodyCase == Frame.BodyOneofCase.MenuSnapshot),
            "MenuSnapshot не должен отправляться при пустом каталоге");
    }

    /// <summary>Группа модификаторов с одной опцией, привязанная к блюду.</summary>
    private static void SeedModifierGroup(SyncSocketSut sut, Guid dishId, string optionName, decimal priceDelta)
    {
        using var db = sut.NewDbContext();
        var groupId = Guid.NewGuid();
        var optionId = Guid.NewGuid();
        db.ModifierGroups.Add(new ModifierGroup
        {
            ModifierGroupId = groupId,
            Name = "Дополнительно",
            MinSelect = 0,
            MaxSelect = 1,
            Options = new List<ModifierOption>
            {
                new() { ModifierOptionId = optionId, ModifierGroupId = groupId, Name = optionName, PriceDelta = priceDelta }
            }
        });
        db.DishModifierGroups.Add(new DishModifierGroup { DishId = dishId, ModifierGroupId = groupId });
        db.SaveChanges();
    }

    private static void ById(IList<Google.Protobuf.WellKnownTypes.Value> items, Guid dishId,
        out Google.Protobuf.WellKnownTypes.Struct fields)
    {
        var item = items.FirstOrDefault(i => i.StructValue.Fields["dish_id"].StringValue == dishId.ToString());
        Assert.True(item is not null, $"Блюдо {dishId} не найдено в снапшоте");
        fields = item!.StructValue;
    }

    [Fact]
    public async Task MenuRequest_WhenNoMenuInEffect_RespondsNotFoundWithoutSnapshot()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            MenuRequest = new MenuRequest { RequestId = rid, PointId = sut.PointId.ToString() }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("fetch_menu", br.Operation);
        Assert.Equal("not_found", br.ErrorCode);
        Assert.False(gateway.Received.Any(f => f.BodyCase == Frame.BodyOneofCase.MenuSnapshot),
            "MenuSnapshot не должен отправляться, когда меню нет");
    }

    // ---------- GetOrderStatus ----------

    [Fact]
    public async Task GetOrderStatus_ReturnsOrderPayloadWithItems()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var (order, item) = sut.SeedOrderWithItem(TestIds.Borsch, stationId: 1, unitPrice: 350m, qty: 2);

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            GetOrderStatus = new GetOrderStatus { RequestId = rid, OrderId = order.OrderId.ToString() }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.True(br.Success);
        Assert.Equal("fetch_order_status", br.Operation);

        var p = br.Payload.Fields;
        Assert.Equal(order.OrderId.ToString(), p["order_id"].StringValue);
        Assert.Equal(1, (int)p["number"].NumberValue);
        Assert.Equal("Accepted", p["status"].StringValue);   // enum-строка (JsonStringEnumConverter)
        Assert.Equal("Hall", p["source"].StringValue);
        Assert.Equal(700, (int)p["total_amount"].NumberValue);
        var items = p["items"].ListValue.Values;
        Assert.Single(items);
        Assert.Equal(item.OrderItemId.ToString(), items[0].StructValue.Fields["order_item_id"].StringValue);
        Assert.Equal("Борщ", items[0].StructValue.Fields["menu_item_name"].StringValue);
        Assert.Equal(2, (int)items[0].StructValue.Fields["qty"].NumberValue);
    }

    [Fact]
    public async Task GetOrderStatus_UnknownOrder_RespondsNotFound()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            GetOrderStatus = new GetOrderStatus { RequestId = rid, OrderId = Guid.NewGuid().ToString() }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("not_found", br.ErrorCode);
    }

    [Fact]
    public async Task GetOrderStatus_BadGuid_RespondsBadRequest()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            GetOrderStatus = new GetOrderStatus { RequestId = rid, OrderId = "not-a-guid" }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("bad_request", br.ErrorCode);
    }

    // ---------- PlaceOnlineOrder ----------

    [Fact]
    public async Task PlaceOnlineOrder_CreatesOrderWithOnlineSource_WritesOutbox_AndNotifiesLocalHub()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var operationId = Guid.NewGuid();
        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            PlaceOnlineOrder = new PlaceOnlineOrder
            {
                RequestId = rid,
                PointId = sut.PointId.ToString(),
                IdempotencyKey = operationId.ToString(),
                Order = ProtoJson.ToStruct(new
                {
                    operation_id = operationId,
                    covers = (short?)2,
                    items = new[] { new { menu_item_id = TestIds.Borsch, qty = 2 } }
                })
            }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.True(br.Success);
        Assert.Equal("create_order", br.Operation);

        var createdId = br.Payload.Fields["order_id"].StringValue;
        using (var db = sut.NewDbContext())
        {
            var order = db.Orders.AsNoTracking()
                .Include(o => o.Items)
                .Single(o => o.OrderId == Guid.Parse(createdId));
            Assert.Equal(OrderSource.Online, order.Source);          // Source=Online — суть LocalApi.CreateOnlineOrderAsync
            Assert.Equal(700m, order.TotalAmount);
            Assert.Equal(operationId, order.OperationId);
            Assert.Single(order.Items);
            Assert.Equal(TestIds.Borsch, order.Items[0].MenuItemId);
            Assert.Equal((short)1, order.Items[0].StationId);        // kitchen
        }

        // Дублирование в облако: durable-событие order.created в outbox.
        Assert.Contains(sut.OutboxRows(), r =>
            r.Type == "order.created"
            && r.DataJson.Contains(createdId)
            && r.DataJson.Contains("\"source\":\"online\""));

        // Локальный хаб (KDS/официанты) тоже получил событие через внутренний нотификатор.
        Assert.Single(sut.HubClient.Created);
        Assert.Equal(Guid.Parse(createdId), sut.HubClient.Created[0].OrderId);
    }

    [Fact]
    public async Task PlaceOnlineOrder_SameOperationIdTwice_IsIdempotent()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var operationId = Guid.NewGuid();

        async Task<BusinessResponse> PlaceAsync()
        {
            var rid = Rid();
            await gateway.SendFrameAsync(new Frame
            {
                PlaceOnlineOrder = new PlaceOnlineOrder
                {
                    RequestId = rid,
                    PointId = sut.PointId.ToString(),
                    IdempotencyKey = operationId.ToString(),
                    Order = ProtoJson.ToStruct(new
                    {
                        operation_id = operationId,
                        items = new[] { new { menu_item_id = TestIds.Coffee, qty = 1 } }
                    })
                }
            });
            return (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        }

        var first = await PlaceAsync();
        var second = await PlaceAsync();

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.Equal(
            first.Payload.Fields["order_id"].StringValue,
            second.Payload.Fields["order_id"].StringValue);

        using (var db = sut.NewDbContext())
            Assert.Equal(1, db.Orders.AsNoTracking().Count(o => o.OperationId == operationId));

        // Второй (идемпотентный) прогон не плодит события в outbox.
        Assert.Single(sut.OutboxRows(), r => r.Type == "order.created");
    }

    [Fact]
    public async Task PlaceOnlineOrder_WrongPointId_RespondsPointIdMismatch()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            PlaceOnlineOrder = new PlaceOnlineOrder
            {
                RequestId = rid,
                PointId = Guid.NewGuid().ToString(),   // чужая точка
                IdempotencyKey = Guid.NewGuid().ToString(),
                Order = ProtoJson.ToStruct(new
                {
                    operation_id = Guid.NewGuid(),
                    items = new[] { new { menu_item_id = TestIds.Borsch, qty = 1 } }
                })
            }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("point_id_mismatch", br.ErrorCode);
        Assert.Equal("create_order", br.Operation);

        using (var db = sut.NewDbContext())
            Assert.Equal(0, db.Orders.AsNoTracking().Count());   // ничего не создано
    }

    [Fact]
    public async Task PlaceOnlineOrder_UnavailableDish_RespondsConflict()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            PlaceOnlineOrder = new PlaceOnlineOrder
            {
                RequestId = rid,
                PointId = sut.PointId.ToString(),
                IdempotencyKey = Guid.NewGuid().ToString(),
                Order = ProtoJson.ToStruct(new
                {
                    operation_id = Guid.NewGuid(),
                    items = new[] { new { menu_item_id = TestIds.Unavailable, qty = 1 } }
                })
            }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("conflict", br.ErrorCode);
    }

    // ---------- GetReservationStatus / PlaceReservation ----------

    [Fact]
    public async Task GetReservationStatus_ReturnsReservationPayload()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;
        var startsAt = DateTime.UtcNow.AddHours(3);
        var reservationId = sut.SeedReservation(startsAt);

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            GetReservationStatus = new GetReservationStatus
            {
                RequestId = rid,
                ReservationId = reservationId.ToString()
            }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.True(br.Success);
        Assert.Equal("fetch_reservation_status", br.Operation);

        var p = br.Payload.Fields;
        Assert.Equal(reservationId.ToString(), p["reservation_id"].StringValue);
        Assert.Equal("Confirmed", p["status"].StringValue);
        Assert.Equal("Иванов", p["guest_name"].StringValue);
        Assert.Equal("5", p["table_number"].StringValue);
    }

    [Fact]
    public async Task GetReservationStatus_Unknown_RespondsNotFound()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            GetReservationStatus = new GetReservationStatus
            {
                RequestId = rid,
                ReservationId = Guid.NewGuid().ToString()
            }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("not_found", br.ErrorCode);
    }

    [Fact]
    public async Task PlaceReservation_WithoutTableNumber_RespondsBadRequest()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            PlaceReservation = new PlaceReservation
            {
                RequestId = rid,
                PointId = sut.PointId.ToString(),
                IdempotencyKey = Guid.NewGuid().ToString(),
                Reservation = ProtoJson.ToStruct(new
                {
                    operation_id = Guid.NewGuid(),
                    starts_at = DateTime.UtcNow.AddHours(5).ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    duration_minutes = 90
                    // table_number не указан
                })
            }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("bad_request", br.ErrorCode);
        Assert.Contains("table_number", br.Message);
    }

    // ---------- GetTablesAvailability ----------

    [Fact]
    public async Task GetTablesAvailability_ReversedWindow_RespondsBadRequest()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var from = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeMilliseconds();
        var to = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();  // to < from

        var rid = Rid();
        await gateway.SendFrameAsync(new Frame
        {
            GetTablesAvailability = new GetTablesAvailability
            {
                RequestId = rid,
                PointId = sut.PointId.ToString(),
                FromUnixMs = from,
                ToUnixMs = to
            }
        });

        var br = (await WaitBusinessAsync(gateway, rid)).BusinessResponse;
        Assert.False(br.Success);
        Assert.Equal("bad_request", br.ErrorCode);
        Assert.Contains("to must be > from", br.Message);
    }

}
