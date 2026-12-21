using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.AspNetCore.SignalR.Client;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Contracts.Orders.Hubs.Events;
using Restaurant.Contracts.Orders.Refit;
using Restaurant.Domain;
using Restaurant.Mobile.KitchenDisplayApp.Models;
using Restaurant.Mobile.KitchenDisplayApp.Services;

namespace Restaurant.Mobile.KitchenDisplayApp.ViewModels;

public sealed partial class OrdersDisplayViewModel : ObservableObject
{
    private readonly IOrdersStore _store;
    private readonly IOrderApi _api;
    private readonly IKitchenHubService _hub;

    // itemId → карточка ; orderId → заказ (для №/стола, которых нет в событиях хаба).
    private readonly Dictionary<Guid, KitchenTicket> _tickets = new();
    private readonly Dictionary<Guid, OrderDto> _orders = new();
    private readonly LaneViewModel[] _lanes;
    private bool _hubWasConnected;                       // для отличия реконнекта от первого коннекта

    [ObservableProperty] public partial LaneViewModel Queued { get; set; }
    [ObservableProperty] public partial LaneViewModel Cooking { get; set; }
    [ObservableProperty] public partial LaneViewModel Ready { get; set; }

    [ObservableProperty] public partial string SelectedStation { get; set; }   // all | kitchen | bar | pastry
    [ObservableProperty] public partial string ConnectionText { get; set; }
    [ObservableProperty] public partial Color ConnectionColor { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public OrdersDisplayViewModel(IOrdersStore store, IOrderApi api, IKitchenHubService hub)
    {
        _store = store;
        _api = api;
        _hub = hub;

        Queued = new LaneViewModel("В очереди", Color.FromArgb("#6B7280"), OrderItemStatus.Accepted);
        Cooking = new LaneViewModel("Готовится", Color.FromArgb("#F59E0B"), OrderItemStatus.InProgress);
        Ready = new LaneViewModel("Готово", Color.FromArgb("#22C55E"), OrderItemStatus.Ready);
        _lanes = new[] { Queued, Cooking, Ready };

        SelectedStation = "all";
        ConnectionText = "Подключение…";
        ConnectionColor = Color.FromArgb("#F59E0B");
        ErrorMessage = string.Empty;

        _hub.OrderCreated += (_, e) => OnOrderCreated(e);
        _hub.OrderItemsAdded += (_, e) => OnOrderItemsAdded(e);
        _hub.OrderItemStatusChanged += (_, e) => OnOrderItemStatusChanged(e);
        _hub.OrderStatusChanged += (_, e) => OnOrderStatusChanged(e);
        _hub.OrderCancelled += (_, e) => OnOrderCancelled(e);
        _hub.ConnectionChanged += (_, s) =>
        {
            OnConn(s);
            // Реконнект = окно потерянных пушей (SignalR не восстанавливает события,
            // отправленные пока соединения не было): перезагружаем доску, иначе
            // новые заказы не появляются до ручного «Обновить».
            if (s is HubConnectionState.Connected && _hubWasConnected)
                _ = LoadAsync();
            if (s is HubConnectionState.Connected) _hubWasConnected = true;
        };

        // Таймер возраста карточек (каждую секунду) — на UI-потоке.
        Device.StartTimer(TimeSpan.FromSeconds(1), () =>
        {
            foreach (var t in _tickets.Values) t.UpdateAge();
            return true;
        });

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        await LoadAsync();
        _ = StartHubWithRetryAsync();
    }

    /// <summary>Перезагрузка доски (кнопка «Обновить»): активные заказы из REST.</summary>
    [RelayCommand]
    private async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var orders = await _store.GetActiveOrdersAsync(CancellationToken.None);
            OnUi(() => RebuildAll(orders));
        }
        catch (Exception ex)
        {
            OnUi(() => SetError("Загрузка не удалась: " + ex.Message));
        }
        finally
        {
            OnUi(() => IsBusy = false);
        }
    }

    /// <summary>Продвинуть позицию в следующий статус (кнопка на карточке).
    /// IsBusy на время REST-вызопа выключает все кнопки карточки — двойной тап не дублирует переход.
    /// Served на доске не показывается → карточку уберёт событие хаба.</summary>
    [RelayCommand]
    private async Task AdvanceAsync(KitchenTicket? ticket)
    {
        if (ticket is null || ticket.IsBusy) return;

        var next = ticket.Status switch
        {
            OrderItemStatus.Accepted => OrderItemStatus.InProgress,
            OrderItemStatus.InProgress => OrderItemStatus.Ready,
            OrderItemStatus.Ready => OrderItemStatus.Served,
            _ => ticket.Status,
        };
        if (next == ticket.Status) return;

        ticket.IsBusy = true;
        try
        {
            var resp = await _api.SetItemStatusAsync(ticket.OrderItemId,
                new SetOrderItemStatusRequest(next, Guid.NewGuid()), CancellationToken.None);
            if (!resp.IsSuccessStatusCode)
                SetError($"Смена статуса не удалась (HTTP {(int)resp.StatusCode}).");
            // UI двигает карточку событие хаба; для Ready→Served оно же убирает карточку.
        }
        catch (Exception ex)
        {
            SetError("Смена статуса: " + ex.Message);
        }
        finally
        {
            ticket.IsBusy = false;
        }
    }

    /// <summary>Закрыть весь заказ сразу: провести все его активные позиции по цепочке до Served.
    /// Сервер разрешает только вперёд (Accepted→InProgress→Ready→Served), скачок → 409, поэтому шаг за шагом.</summary>
    [RelayCommand]
    private async Task CloseOrderAsync(Guid orderId)
    {
        var items = _tickets.Values.Where(t => t.OrderId == orderId && IsBoardStatus(t.Status)).ToList();
        if (items.Count == 0) return;

        foreach (var t in items) t.IsBusy = true;
        try
        {
            await Task.WhenAll(items.Select(CloseOneAsync));
        }
        finally
        {
            foreach (var t in items) t.IsBusy = false;
        }
    }

    private async Task CloseOneAsync(KitchenTicket t)
    {
        var steps = t.Status switch
        {
            OrderItemStatus.Accepted => new[] { OrderItemStatus.InProgress, OrderItemStatus.Ready, OrderItemStatus.Served },
            OrderItemStatus.InProgress => new[] { OrderItemStatus.Ready, OrderItemStatus.Served },
            OrderItemStatus.Ready => new[] { OrderItemStatus.Served },
            _ => Array.Empty<OrderItemStatus>(),
        };
        foreach (var next in steps)
        {
            try
            {
                var r = await _api.SetItemStatusAsync(t.OrderItemId,
                    new SetOrderItemStatusRequest(next, Guid.NewGuid()), CancellationToken.None);
                if (!r.IsSuccessStatusCode)
                {
                    OnUi(() => SetError($"Закрыть заказ: HTTP {(int)r.StatusCode}."));
                    return;
                }
                // Каждая ступень пушит OrderItemStatusChanged → карточка переезжает/убирается.
            }
            catch (Exception ex)
            {
                OnUi(() => SetError("Закрыть заказ: " + ex.Message));
                return;
            }
        }
    }

    /// <summary>Отказаться от позиции: POST /api/order-items/{id}/cancel. Сервер (после фикса) пушит
    /// OrderItemStatusChanged(Cancelled) → хаб уберёт карточку на всех дисплеях</summary>
    private const string OtherReason = "Другая причина…";

    [RelayCommand]
    private async Task RefuseAsync(KitchenTicket? ticket)
    {
        if (ticket is null || ticket.IsBusy) return;

        var reason = await AskRefuseReasonAsync(ticket);
        if (reason is null) return; // пользователь закрыл диалог — ничего не делаем

        ticket.IsBusy = true;
        try
        {
            var resp = await _api.CancelItemAsync(ticket.OrderItemId,
                new CancelRequest(reason), CancellationToken.None);
            if (resp.IsSuccessStatusCode)
                RemoveTicket(ticket.OrderItemId);
            else
                SetError($"Отказ не удался (HTTP {(int)resp.StatusCode}).");
        }
        catch (Exception ex)
        {
            SetError("Отказ: " + ex.Message);
        }
        finally
        {
            ticket.IsBusy = false;
        }
    }

    /// <summary>Диалог причины: быстрые варианты или ввод своей. null = отмена.</summary>
    private static async Task<string?> AskRefuseReasonAsync(KitchenTicket ticket)
    {
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        if (page is null) return null;

        var choice = await page.DisplayActionSheetAsync(
            $"Причина отказа: {ticket.MenuItemName}",
            "Отмена", null,
            "Закончился продукт",
            "Не успеваем / перегруз кухни",
            "Позиция недоступна",
            OtherReason);

        if (choice is null or "Отмена") return null;
        if (choice != OtherReason) return choice;

        var custom = await page.DisplayPromptAsync(
            "Причина отказа", "Опишите причину:",
            accept: "Отказать", cancel: "Отмена",
            placeholder: "Например: нет сыра для пиццы",
            maxLength: 200, keyboard: Keyboard.Text);

        return string.IsNullOrWhiteSpace(custom) ? null : custom.Trim();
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


    private void OnOrderCreated(OrderCreatedEvent e)
    {
        OnUi(() =>
        {
            var order = e.Order;
            _orders[order.OrderId] = order;
            AddItems(order, order.Items);
        });
    }

    private void OnOrderItemsAdded(OrderItemsAddedEvent e)
    {
        // В событии нет №/стола заказа — если заказа нет в кэше, подтянем через REST.
        OnUi(async () =>
        {
            try
            {
                if (!_orders.TryGetValue(e.OrderId, out var order))
                {
                    var r = await _api.GetAsync(e.OrderId, CancellationToken.None);
                    if (r.IsSuccessStatusCode && r.Content is { } o)
                    {
                        _orders[e.OrderId] = o;
                        order = o;
                    }
                }
                if (order is null) return;
                AddItems(order, e.AddedItems);
            }
            catch (Exception ex)
            {
                SetError("Подгрузка заказа не удалась: " + ex.Message);
            }
        });
    }

    private void OnOrderItemStatusChanged(OrderItemStatusChangedEvent e)
    {
        OnUi(async () =>
        {
            if (!_tickets.TryGetValue(e.ItemId, out var t))
            {
                // Карточки нет (пропущен OrderCreated при реконнекте): без подтяжки
                // событие молча игнорировалось и позиция не появлялась до ручного
                // «Обновить». Тянем заказ и применяем смену статуса.
                await PullMissingOrderAsync(e.OrderId);
                if (!_tickets.TryGetValue(e.ItemId, out t)) return;
            }
            // Served/Cancelled на доске не показываются → убираем карточку.
            if (e.NewStatus is OrderItemStatus.Served or OrderItemStatus.Cancelled)
            {
                RemoveTicketFromLanes(t);
                _tickets.Remove(e.ItemId);
                return;
            }
            RemoveTicketFromLanes(t);
            t.ApplyStatus(e.NewStatus, e.AtUtc);
            AddTicketVisible(t);
        });
    }

    private void OnOrderStatusChanged(OrderStatusChangedEvent e)
    {
        OnUi(async () =>
        {
            if (e.NewStatus is OrderStatus.Cancelled or OrderStatus.Paid)
            {
                RemoveOrderTickets(e.OrderId);
                return;
            }
            // Нетерминальная смена статуса заказа, которого нет на доске:
            // заказ мог прийти мимо нас — тянем и показываем его позиции.
            if (!_orders.ContainsKey(e.OrderId))
                await PullMissingOrderAsync(e.OrderId);
        });
    }

    /// <summary>Самовосстановление доски: подтянуть заказ по REST и добавить его
    /// активные позиции на доску. Вызывается из обработчиков событий хаба,
    /// когда событие ссылается на неизвестную доске позицию/заказ.</summary>
    private async Task PullMissingOrderAsync(Guid orderId)
    {
        if (_orders.ContainsKey(orderId)) return;
        try
        {
            var r = await _api.GetAsync(orderId, CancellationToken.None);
            if (r.IsSuccessStatusCode && r.Content is { } o)
            {
                _orders[o.OrderId] = o;
                AddItems(o, o.Items);
            }
        }
        catch (Exception ex) { SetError("Подгрузка заказа не удалась: " + ex.Message); }
    }

    private void OnOrderCancelled(OrderCancelledEvent e)
    {
        OnUi(() =>
        {
            RemoveOrderTickets(e.OrderId);
            if (!string.IsNullOrWhiteSpace(e.Reason))
                SetError("Заказ отменён: " + e.Reason);
        });
    }

    private void AddItems(OrderDto order, IReadOnlyList<OrderItemDto> items)
    {
        var (table, source) = OrderDisplay(order);
        foreach (var item in items)
        {
            if (!IsBoardStatus(item.Status)) continue;
            if (_tickets.ContainsKey(item.OrderItemId)) continue;
            var t = new KitchenTicket(item, order.Number, table, source);
            _tickets[item.OrderItemId] = t;
            AddTicketVisible(t);
        }
    }

    private void AddTicketVisible(KitchenTicket t)
    {
        if (!IsVisible(t)) return;
        if (LaneForStatus(t.Status) is { } lane)
            InsertSorted(lane, t);
    }

    private void RemoveTicketFromLanes(KitchenTicket t)
    {
        foreach (var lane in _lanes) lane.Tickets.Remove(t);
    }

    private void RemoveTicket(Guid itemId)
    {
        if (_tickets.TryGetValue(itemId, out var t))
        {
            RemoveTicketFromLanes(t);
            _tickets.Remove(itemId);
        }
    }

    private void RemoveOrderTickets(Guid orderId)
    {
        var ids = _tickets.Where(kv => kv.Value.OrderId == orderId).Select(kv => kv.Key).ToList();
        foreach (var id in ids) RemoveTicket(id);
    }

    private void RebuildAll(IReadOnlyList<OrderDto> orders)
    {
        _tickets.Clear();
        _orders.Clear();
        foreach (var lane in _lanes) lane.Tickets.Clear();

        foreach (var o in orders)
        {
            _orders[o.OrderId] = o;
            var (table, source) = OrderDisplay(o);
            foreach (var item in o.Items)
            {
                if (!IsBoardStatus(item.Status)) continue;
                _tickets[item.OrderItemId] = new KitchenTicket(item, o.Number, table, source);
            }
        }
        RefillLanes();
    }

    /// <summary>Фильтр изменился — перестроить колонки из _tickets по текущему фильтру.</summary>
    [RelayCommand]
    private void SelectStation(string station)
    {
        SelectedStation = station;
        RefillLanes();
    }

    private void RefillLanes()
    {
        foreach (var lane in _lanes)
        {
            lane.Tickets.Clear();
            var matching = _tickets.Values
                .Where(t => t.Status == lane.Status && IsVisible(t))
                .OrderBy(t => t.Course ?? 99)
                .ThenBy(t => AgeSeconds(t));
            foreach (var t in matching) lane.Tickets.Add(t);
        }
    }
    private LaneViewModel? LaneForStatus(OrderItemStatus s) => _lanes.FirstOrDefault(l => l.Status == s);

    private bool IsVisible(KitchenTicket t)
        => SelectedStation == "all" || t.StationCode == SelectedStation;

    private static bool IsBoardStatus(OrderItemStatus s)
        => s is OrderItemStatus.Accepted or OrderItemStatus.InProgress or OrderItemStatus.Ready;

    private static (string table, string source) OrderDisplay(OrderDto o)
    {
        var table = string.IsNullOrWhiteSpace(o.TableNumber) ? "На вынос" : $"Стол {o.TableNumber}";
        var source = o.Source == OrderSource.Online ? "Онлайн" : "Зал";
        return (table, source);
    }

    private static void InsertSorted(LaneViewModel lane, KitchenTicket t)
    {
        int i = 0;
        foreach (var existing in lane.Tickets)
        {
            if (CompareTickets(t, existing) < 0) break;
            i++;
        }
        lane.Tickets.Insert(i, t);
    }

    private static int CompareTickets(KitchenTicket a, KitchenTicket b)
    {
        var ca = a.Course ?? 99;
        var cb = b.Course ?? 99;
        if (ca != cb) return ca.CompareTo(cb);
        return AgeSeconds(a).CompareTo(AgeSeconds(b));
    }

    private static double AgeSeconds(KitchenTicket t)
    {
        var anchor = t.Status switch
        {
            OrderItemStatus.InProgress => t.AcceptedAt ?? t.CreatedAt,
            OrderItemStatus.Ready => t.ReadyAt ?? t.CreatedAt,
            _ => t.CreatedAt,
        };
        return Math.Max(0, (DateTime.UtcNow - anchor).TotalSeconds);
    }

    private void SetError(string msg)
    {
        ErrorMessage = msg;
        OnPropertyChanged(nameof(HasError));
        // авто-очистка через 4 секунды
        Device.StartTimer(TimeSpan.FromSeconds(4), () =>
        {
            ErrorMessage = string.Empty;
            OnPropertyChanged(nameof(HasError));
            return false;
        });
    }

    private static void OnUi(Action a) => MainThread.BeginInvokeOnMainThread(a);

    private async Task StartHubWithRetryAsync()
    {
        while (true)
        {
            try
            {
                await _hub.StartAsync(CancellationToken.None);
                return;
            }
            catch (Exception ex)
            {
                OnConn(HubConnectionState.Disconnected);
                OnUi(() => SetError("Хаб недоступен: " + ex.Message));
                await Task.Delay(5000);
            }
        }
    }
}
