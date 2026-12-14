using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Mobile.WaiterApp.Models;
using Restaurant.Mobile.WaiterApp.Services;
using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class ServeViewModel : ObservableObject
{
    public IOrderBoardService Board { get; }

    public ServeViewModel(IOrderBoardService board) => Board = board;

    /// <summary>Отметить «Подано»: готовую позицию (или весь готовый заказ) уносят, статус → Served</summary>
    [RelayCommand]
    private async Task MarkServedAsync(ReadyToServeRow? row)
    {
        if (row is null) return;
        await Board.MarkServedAsync(row);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await Board.RefreshAsync();
}