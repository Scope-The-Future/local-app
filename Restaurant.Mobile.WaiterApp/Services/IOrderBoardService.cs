using Restaurant.Mobile.WaiterApp.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace Restaurant.Mobile.WaiterApp.Services;

public interface IOrderBoardService
{
    /// <summary>Вкладка «Заказы»: активные заказы (есть позиции в работе Accepted/InProgress). Read-only.</summary>
    ObservableCollection<WaiterOrderRow> ActiveOrders { get; }

    /// <summary>Вкладка «Подача»: готовые к подаче позиции (Ready), сгруппированные по заказам</summary>
    ObservableCollection<ReadyToServeRow> ReadyItems { get; }

    /// <summary>Сколько строк к подаче — для красного бейджа на табе</summary>
    int ReadyCount { get; }
    bool HasReady { get; }
    bool HasActive { get; }

    string ConnectionText { get; }
    Color ConnectionColor { get; }
    bool IsBusy { get; }       // загрузка/refresh
    string ErrorMessage { get; }
    bool HasError { get; }

    /// <summary>Перезагрузка состояния (кнопка «Обновить» / старт / реконнект)</summary>
    Task RefreshAsync(bool quiet);

    /// <summary>Отметить «Подано»: Ready→Served через REST. Если вся строка — весь заказ, подаются все его готовые позиции.</summary>
    Task MarkServedAsync(ReadyToServeRow row);

    /// <summary>Раскрыть/свернуть позиции заказа во вкладке «Заказы».</summary>
    void ToggleExpand(WaiterOrderRow row);
}