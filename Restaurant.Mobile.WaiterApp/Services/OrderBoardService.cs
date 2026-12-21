using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.AspNetCore.SignalR.Client;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Contracts.Orders.Hubs.Events;
using Restaurant.Contracts.Orders.Refit;
using Restaurant.Domain;
using Restaurant.Mobile.WaiterApp.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace Restaurant.Mobile.WaiterApp.Services;

public sealed partial class OrderBoardService : ObservableObject, IOrderBoardService
{
    private readonly IOrderApi _api;
    private readonly IOrderHubService _hub;

    private readonly Dictionary<Guid, WaiterOrderRow> _orderRows = new();
    private readonly Dictionary<Guid, WaiterItemRow> _itemIndex = new();
    private readonly HashSet<Guid> _expanded = new();   // раскрытые заказы (переживает перестройку)
    private readonly HashSet<Guid> _inFlight = new();   // itemId / orderId в REST-вызове «Подано»
    private bool _hubWasConnected;                       // для отличия реконнекта от первого коннекта

    public ObservableCollection<WaiterOrderRow> ActiveOrders { get; } = new();
    public ObservableCollection<ReadyToServeRow> ReadyItems { get; } = new();

    [ObservableProperty] public partial int ReadyCount { get; set; }
    [ObservableProperty] public partial string ConnectionText { get; set; } = "Подключение…";
    [ObservableProperty] public partial Color ConnectionColor { get; set; } = Color.FromArgb("#F59E0B");
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasReady => ReadyCount > 0;
    public bool HasActive => ActiveOrders.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public OrderBoardService(IOrderApi api, IOrderHubService hub)
    {
        _api = api;
        _hub = hub;

        ActiveOrders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasActive));
        ReadyItems.CollectionChanged += (_, _) => { /* ReadyCount меняется явно в RebuildReadyItems */ };

        _hub.OrderCreated += (_, e) => OnOrderCreated(e);
        _hub.OrderItemsAdded += (_, e) => OnOrderItemsAdded(e);
        _hub.OrderItemStatusChanged += (_, e) => OnOrderItemStatusChanged(e);
        _hub.OrderStatusChanged += (_, e) => OnOrderStatusChanged(e);
        _hub.OrderCancelled += (_, e) => OnOrderCancelled(e);
        _hub.ConnectionChanged += (_, s) =>
        {
            OnConn(s);
            // Реконнект = окно потерянных пушей (SignalR не доставляет события,
            // отправленные пока соединения не было). Перезагружаем доску тихо,
            // иначе она «замораживается» до ручного обновления.
            if (s is HubConnectionState.Connected && _hubWasConnected)
                _ = RefreshAsync(quiet: true);
            if (s is HubConnectionState.Connected) _hubWasConnected = true;
        };

        _ = InitializeAsync();
    }

    partial void OnReadyCountChanged(int value) => OnPropertyChanged(nameof(HasReady));

    private async Task InitializeAsync()
    {
        await RefreshAsync();
        _ = StartHubWithRetryAsync();
    }

    // загрузка

    /// <summary>Перезагрузка доски. quiet=true — фоновая (после реконнекта хаба):
    /// без индикатора IsBusy, чтобы не мигал UI.</summary>
    public async Task RefreshAsync(bool quiet = false)
    {
        if (!quiet) IsBusy = true;
        try
        {
            var listResp = await _api.ListAsync(null, null, CancellationToken.None);
            if (!listResp.IsSuccessStatusCode || listResp.Content is null)
            {
                OnUi(() => SetError($"Загрузка не удалась (HTTP {listResp.StatusCode})."));
                return;
            }
            var active = listResp.Content
                .Where(s => s.Status is OrderStatus.Accepted or OrderStatus.Cooking or OrderStatus.Ready)
                .ToList();
            var orders = new List<OrderDto>(active.Count);
            foreach (var s in active)
            {
                var r = await _api.GetAsync(s.OrderId, CancellationToken.None);
                if (r.IsSuccessStatusCode && r.Content is { } o) orders.Add(o);
            }
            OnUi(() =>
            {
                _orderRows.Clear();
                _itemIndex.Clear();
                foreach (var o in orders)
                {
                    var row = BuildRow(o);
                    if (row.Items.Count == 0) continue;   // нет активных позиций — не показываем
                    row.IsExpanded = _expanded.Contains(o.OrderId);
                    _orderRows[o.OrderId] = row;
                }
                RebuildAll();
            });
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Загрузка: " + ex.Message));
        }
        finally
        {
            OnUi(() => IsBusy = false);
        }
    }

    /// <summary>Отметить «Подано»: Ready → Served через REST. Сервер пушит OrderItemStatusChanged(Served)
    /// → обработчик уберёт строку из <see cref="ReadyItems"/> и обновит заказ.</summary>
    public async Task MarkServedAsync(ReadyToServeRow row)
    {
        if (row.IsWholeOrder)
        {
            if (_inFlight.Contains(row.OrderId)) return;
            _inFlight.Add(row.OrderId);
            row.IsBusy = true;
            try
            {
                if (_orderRows.TryGetValue(row.OrderId, out var order))
                {
                    var ids = order.Items.Where(i => i.Status == OrderItemStatus.Ready)
                        .Select(i => i.OrderItemId).ToList();
                    foreach (var id in ids)
                    {
                        try
                        {
                            var r = await _api.SetItemStatusAsync(id,
                                new SetOrderItemStatusRequest(OrderItemStatus.Served, Guid.NewGuid()), CancellationToken.None);
                            if (!r.IsSuccessStatusCode) SetError($"Подано: HTTP {r.StatusCode}.");
                        }
                        catch (Exception ex) { SetError("Подано: " + ex.Message); }
                    }
                }
            }
            finally { _inFlight.Remove(row.OrderId); }
        }
        else
        {
            if (_inFlight.Contains(row.OrderItemId)) return;
            _inFlight.Add(row.OrderItemId);
            row.IsBusy = true;
            try
            {
                var r = await _api.SetItemStatusAsync(row.OrderItemId,
                    new SetOrderItemStatusRequest(OrderItemStatus.Served, Guid.NewGuid()), CancellationToken.None);
                if (!r.IsSuccessStatusCode) SetError($"Подано: HTTP {r.StatusCode}.");
            }
            catch (Exception ex) { SetError("Подано: " + ex.Message); }
            finally { _inFlight.Remove(row.OrderItemId); }
        }
    }

    public void ToggleExpand(WaiterOrderRow row)
    {
        row.IsExpanded = !row.IsExpanded;
        if (row.IsExpanded) _expanded.Add(row.OrderId);
        else _expanded.Remove(row.OrderId);
    }

    private void OnOrderCreated(OrderCreatedEvent e)
    {
        OnUi(() =>
        {
            var o = e.Order;
            if (o.Status is OrderStatus.Served or OrderStatus.Paid or OrderStatus.Cancelled) return;
            if (_orderRows.ContainsKey(o.OrderId)) return;
            var row = BuildRow(o);
            if (row.Items.Count == 0) return;
            _orderRows[o.OrderId] = row;
            RebuildAll();
        });
    }

    private void OnOrderItemsAdded(OrderItemsAddedEvent e)
    {
        OnUi(async () =>
        {
            try
            {
                if (!_orderRows.TryGetValue(e.OrderId, out var row))
                {
                    // Заказ не на доске (пропущен OrderCreated): подтягиваем целиком —
                    // добавленные позиции уже внутри; локально прикреплять нечего.
                    await PullMissingOrderAsync(e.OrderId);
                    return;
                }
                foreach (var item in e.AddedItems)
                {
                    if (item.Status is OrderItemStatus.Served or OrderItemStatus.Cancelled) continue;
                    if (_itemIndex.ContainsKey(item.OrderItemId)) continue;
                    var ir = new WaiterItemRow(item.OrderItemId, item.MenuItemName, item.Qty,
                        item.Course, item.Seat, item.Notes, item.Status);
                    _itemIndex[item.OrderItemId] = ir;
                    row.AttachItem(ir);
                }
                RebuildAll();
            }
            catch (Exception ex) { SetError("Подгрузка заказа: " + ex.Message); }
        });
    }

    private void OnOrderItemStatusChanged(OrderItemStatusChangedEvent e)
    {
        OnUi(async () =>
        {
            if (!_itemIndex.TryGetValue(e.ItemId, out var item))
            {
                // Позиция неизвестна доске (пропущен OrderCreated при реконнекте):
                // без этого событие молча игнорировалось и заказ «не существовал»
                // до ручного обновления. Подтягиваем заказ и применяем смену.
                await PullMissingOrderAsync(e.OrderId);
                if (!_itemIndex.TryGetValue(e.ItemId, out item)) return;
            }
            item.Status = e.NewStatus;
            RebuildAll();
        });
    }

    private void OnOrderStatusChanged(OrderStatusChangedEvent e)
    {
        OnUi(async () =>
        {
            // Терминальные статусы заказа — снять с доски
            if (e.NewStatus is OrderStatus.Served or OrderStatus.Paid or OrderStatus.Cancelled)
            {
                RemoveOrder(e.OrderId);
                return;
            }
            // Нетерминальная смена статуса заказа, которого нет на доске:
            // заказ мог прийти мимо нас (потерянный OrderCreated) — показываем его.
            if (!_orderRows.ContainsKey(e.OrderId))
                await PullMissingOrderAsync(e.OrderId);
        });
    }

    /// <summary>Самовосстановление доски: подтянуть заказ по REST и добавить на доску,
    /// если у него есть активные позиции. Вызывается из обработчиков событий хаба,
    /// когда событие ссылается на неизвестный доске заказ/позицию.</summary>
    private async Task PullMissingOrderAsync(Guid orderId)
    {
        if (_orderRows.ContainsKey(orderId)) return;
        try
        {
            var r = await _api.GetAsync(orderId, CancellationToken.None);
            if (r.IsSuccessStatusCode && r.Content is { } o
                && o.Status is OrderStatus.Accepted or OrderStatus.Cooking or OrderStatus.Ready
                && !_orderRows.ContainsKey(o.OrderId))
            {
                var row = BuildRow(o);
                if (row.Items.Count > 0)
                {
                    _orderRows[o.OrderId] = row;
                    RebuildAll();
                }
            }
        }
        catch (Exception ex) { SetError("Подгрузка заказа: " + ex.Message); }
    }

    private void OnOrderCancelled(OrderCancelledEvent e)
    {
        OnUi(() =>
        {
            RemoveOrder(e.OrderId);
            if (!string.IsNullOrWhiteSpace(e.Reason))
                SetError($"Заказ #{e.OrderId.ToString()[..8]} отменён: {e.Reason}");
        });
    }

    private void RemoveOrder(Guid orderId)
    {
        if (_orderRows.TryGetValue(orderId, out var row))
        {
            foreach (var it in row.Items) _itemIndex.Remove(it.OrderItemId);
            _orderRows.Remove(orderId);
            RebuildAll();
        }
    }

    private void RebuildAll()
    {
        // Убираем заказы без активных позици
        var dead = _orderRows.Values.Where(r => r.ActiveCount == 0).Select(r => r.OrderId).ToList();
        foreach (var id in dead)
        {
            var row = _orderRows[id];
            foreach (var it in row.Items) _itemIndex.Remove(it.OrderItemId);
            _orderRows.Remove(id);
        }
        RebuildActiveOrders();
        RebuildReadyItems();
    }

    /// <summary>Синхронизируем ActiveOrders с заказами, где есть позиции в работе (Accepted/InProgress).
    /// Diff-обновление (без Clear) — сохраняем раскрытые строки и их позиции.</summary>
    private void RebuildActiveOrders()
    {
        var wantSet = _orderRows.Values.Where(r => r.HasCooking).ToHashSet();
        foreach (var r in ActiveOrders.Where(r => !wantSet.Contains(r)).ToList())
            ActiveOrders.Remove(r);

        var existing = ActiveOrders.ToHashSet();
        foreach (var r in _orderRows.Values.OrderBy(o => o.OrderNumber))
            if (r.HasCooking && !existing.Contains(r))
                ActiveOrders.Add(r);
    }

    /// <summary>Готовые к подаче позиции, сгруппированные по заказам. Если все активные позиции заказа Ready —
    /// одна строка «подать весь заказ»; иначе по строке на каждое готовое блюдо.</summary>
    private void RebuildReadyItems()
    {
        ReadyItems.Clear();
        foreach (var order in _orderRows.Values.OrderBy(o => o.OrderNumber))
        {
            var ready = order.Items.Where(i => i.Status == OrderItemStatus.Ready).ToList();
            if (ready.Count == 0) continue;

            var allReady = order.Items.All(i => i.Status == OrderItemStatus.Ready);
            if (allReady)
            {
                var row = new ReadyToServeRow(Guid.Empty, order.OrderId, order.OrderNumber,
                    order.TableDisplay, null, 0, null, null, whole: true);
                if (_inFlight.Contains(order.OrderId)) row.IsBusy = true;
                ReadyItems.Add(row);
            }
            else
            {
                foreach (var item in ready.OrderBy(i => i.Course ?? 99).ThenBy(i => i.Seat ?? 99))
                {
                    var row = new ReadyToServeRow(item.OrderItemId, order.OrderId, order.OrderNumber,
                        order.TableDisplay, item.MenuItemName, item.Qty, item.Course, item.Seat, whole: false);
                    if (_inFlight.Contains(item.OrderItemId)) row.IsBusy = true;
                    ReadyItems.Add(row);
                }
            }
        }
        ReadyCount = ReadyItems.Count;
    }

    private WaiterOrderRow BuildRow(OrderDto o)
    {
        var (table, source) = OrderDisplay(o);
        var row = new WaiterOrderRow(o.OrderId, o.Number, table, source);
        foreach (var item in o.Items)
        {
            if (item.Status is OrderItemStatus.Served or OrderItemStatus.Cancelled) continue;
            var ir = new WaiterItemRow(item.OrderItemId, item.MenuItemName, item.Qty,
                item.Course, item.Seat, item.Notes, item.Status);
            _itemIndex[item.OrderItemId] = ir;
            row.AttachItem(ir);
        }
        return row;
    }

    private static (string table, string source) OrderDisplay(OrderDto o)
    {
        var table = string.IsNullOrWhiteSpace(o.TableNumber) ? "На вынос" : $"Стол {o.TableNumber}";
        var source = o.Source == OrderSource.Online ? "Онлайн" : "Зал";
        return (table, source);
    }

    private void OnConn(HubConnectionState s)
    {
        OnUi(() =>
        {
            (ConnectionText, ConnectionColor) = s switch
            {
                HubConnectionState.Connected => ("Хаб подключён", Color.FromArgb("#22C55E")),
                HubConnectionState.Connecting => ("Подключение…", Color.FromArgb("#F59E0B")),
                HubConnectionState.Reconnecting => ("Переподключение…", Color.FromArgb("#F59E0B")),
                _ => ("Нет связи с хабом", Color.FromArgb("#EF4444")),
            };
        });
    }

    private void SetError(string msg)
    {
        ErrorMessage = msg;
        OnPropertyChanged(nameof(HasError));
        Device.StartTimer(TimeSpan.FromSeconds(4), () =>
        {
            ErrorMessage = string.Empty;
            OnPropertyChanged(nameof(HasError));
            return false;
        });
    }

    private async Task StartHubWithRetryAsync()
    {
        while (true)
        {
            try { await _hub.StartAsync(CancellationToken.None); return; }
            catch (Exception ex)
            {
                OnConn(HubConnectionState.Disconnected);
                OnUi(() => SetError("Хаб недоступен: " + ex.Message));
                await Task.Delay(5000);
            }
        }
    }

    private static void OnUi(Action a) => MainThread.BeginInvokeOnMainThread(a);
}