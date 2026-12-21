using Restaurant.Mobile.ShefApp.Models;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.ShefApp.Services;

public interface IStopListService
{
    /// <summary>Строки стоп-листа (все блюда + состояние). Перестраивается при <see cref="RefreshAsync"/>.</summary>
    ObservableCollection<StopListRow> Rows { get; }

    bool IsBusy { get; }
    string ErrorMessage { get; }
    bool HasError { get; }

    /// <summary>Перезагрузка: все блюда + стоп-лист, мёрдж. Вызывается кнопкой «Обновить» / старт / после toggle.</summary>
    Task RefreshAsync();

    /// <summary>Поставить блюдо в стоп (с причиной) или убрать (если уже в стопе). Возвращает true при успехе.</summary>
    Task<bool> ToggleAsync(Guid dishId, string? reason = null);
}