using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Mobile.WaiterApp.Models;
using Restaurant.Mobile.WaiterApp.Services;
namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class OrdersViewModel : ObservableObject
{
    public IOrderBoardService Board { get; }

    public OrdersViewModel(IOrderBoardService board) => Board = board;

    /// <summary>Раскрыть/свернуть список позиций заказа (со статусами блюд)</summary>
    [RelayCommand]
    private void ToggleExpand(WaiterOrderRow? row)
    {
        if (row is not null) Board.ToggleExpand(row);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await Board.RefreshAsync();
}