using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Server.Controllers;
using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Server.Tests;

public static class StopListTestIds
{
    // Готовые блюда из сида SqliteTestDb (TestIds.Borsch/Coffee/Unavailable/Stopped).
    // Stopped (4444...) уже в стоп-листе сида — используем для теста upsert/patch/remove.
    public static readonly Guid DraftDish = Guid.Parse("66666666-6666-4666-8666-666666666666");
}

/// <summary>
/// System-Under-Test для стоп-листа: свежая SQLite-БД (<see cref="SqliteTestDb"/>) + StopListController.
/// Дополнительно сеем Draft-блюдо (стоп-лист может касаться не только Approved). Header X-User-Id —
/// через ControllerContext (контроллер читает HttpContext.Request.Headers).
/// </summary>
public sealed class StopListSut : IDisposable
{
    public SqliteTestDb Db { get; }
    public StopListController Controller { get; }
    public Guid ChefId { get; }

    public StopListSut(Guid? chefId = null)
    {
        Db = new SqliteTestDb();
        ChefId = chefId ?? Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        using (var seed = Db.NewSeedContext())
        {
            seed.Dishes.Add(new Dish
            {
                DishId = StopListTestIds.DraftDish,
                Code = "salad",
                Name = "Цезарь",
                Category = "salads",
                Station = Station.Kitchen,
                BasePrice = 380m,
                Status = PublicationStatus.Draft,
            });
            seed.SaveChanges();
        }
        Controller = new StopListController(Db.Db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    Request = { Headers = { ["X-User-Id"] = ChefId.ToString() } }
                }
            }
        };
    }

    public void Dispose() => Db.Dispose();
}

public class StopListTests
{
    // ----------------- List -----------------

    [Fact]
    public async Task List_ReturnsSeededStop_WithDishName()
    {
        using var sut = new StopListSut();
        var result = await sut.Controller.List(default);

        Assert.Equal(200, result.Status());
        var list = result.Get<IReadOnlyList<StopListItemDto>>();
        var stopped = Assert.Single(list);
        Assert.Equal(TestIds.Stopped, stopped.MenuItemId);
        Assert.Equal("Чай", stopped.DishName);
        Assert.Equal("tea", stopped.DishCode);
        Assert.Equal("out of stock", stopped.Reason);
    }

    // ----------------- Add (create) -----------------

    [Fact]
    public async Task Add_NewDish_Creates_201_WithCreatedBy()
    {
        using var sut = new StopListSut();
        var req = new AddToStopListRequest(StopListTestIds.DraftDish, Reason: "Нет спаржи");

        var result = await sut.Controller.Add(req, default);

        Assert.Equal(201, result.Status());
        var dto = result.Get<StopListItemDto>();
        Assert.Equal(StopListTestIds.DraftDish, dto.MenuItemId);
        Assert.Equal("Цезарь", dto.DishName);
        Assert.Equal("salad", dto.DishCode);
        Assert.Equal("Нет спаржи", dto.Reason);
        Assert.Equal(sut.ChefId, dto.CreatedBy);
    }

    [Fact]
    public async Task Add_UnknownDish_Returns404()
    {
        using var sut = new StopListSut();
        var req = new AddToStopListRequest(Guid.NewGuid());

        var result = await sut.Controller.Add(req, default);

        Assert.Equal(404, result.Status());
    }

    [Fact]
    public async Task Add_EmptyMenuItemId_Returns400()
    {
        using var sut = new StopListSut();
        var req = new AddToStopListRequest(Guid.Empty);

        var result = await sut.Controller.Add(req, default);

        Assert.Equal(400, result.Status());
    }

    // ----------------- Add (upsert) -----------------

    [Fact]
    public async Task Add_AlreadyStopped_UpdatesReason_200_KeepsCreatedAt()
    {
        using var sut = new StopListSut();
        // Stopped уже в стоп-листе с Reason="out of stock". Меняем причину.
        var before = (await sut.Controller.List(default)).Get<IReadOnlyList<StopListItemDto>>()
            .Single(x => x.MenuItemId == TestIds.Stopped);
        var req = new AddToStopListRequest(TestIds.Stopped, Reason: "quality issue");

        var result = await sut.Controller.Add(req, default);

        Assert.Equal(200, result.Status());   // upsert, не 201
        var dto = result.Get<StopListItemDto>();
        Assert.Equal("quality issue", dto.Reason);
        Assert.Equal(before.CreatedAt, dto.CreatedAt);   // CreatedAt не трогаем
    }

    // ----------------- UpdateReason -----------------

    [Fact]
    public async Task UpdateReason_Existing_Stop_PatchesReason()
    {
        using var sut = new StopListSut();
        var req = new UpdateStopListRequest("истёк срок годности");

        var result = await sut.Controller.UpdateReason(TestIds.Stopped, req, default);

        Assert.Equal(200, result.Status());
        Assert.Equal("истёк срок годности", result.Get<StopListItemDto>().Reason);
    }

    [Fact]
    public async Task UpdateReason_NotInStopList_Returns404()
    {
        using var sut = new StopListSut();
        var req = new UpdateStopListRequest("x");

        var result = await sut.Controller.UpdateReason(StopListTestIds.DraftDish, req, default);

        Assert.Equal(404, result.Status());
    }

    [Fact]
    public async Task Remove_Existing_Stop_Removes_204()
    {
        using var sut = new StopListSut();

        var result = await sut.Controller.Remove(TestIds.Stopped, default);

        // проверяем статус-код через базовый класс StatusCodeResult
        var statusCodeResult = Assert.IsAssignableFrom<StatusCodeResult>(result);
        Assert.Equal(204, statusCodeResult.StatusCode);

        // Проверим, что действительно ушло из листа.
        var listResult = await sut.Controller.List(default);
        var list = listResult.Get<IReadOnlyList<StopListItemDto>>(); // .Get работает, если List возвращает ActionResult<T>
        Assert.Empty(list);
    }

    [Fact]
    public async Task Remove_NotInStopList_Returns204_Idempotent()
    {
        using var sut = new StopListSut();

        var result = await sut.Controller.Remove(StopListTestIds.DraftDish, default);

        //  аналогично проверяем статус-код
        var statusCodeResult = Assert.IsAssignableFrom<StatusCodeResult>(result);
        Assert.Equal(204, statusCodeResult.StatusCode);
    }
}