using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Domain;
using Restaurant.Mobile.WaiterApp.Models;
using Restaurant.Mobile.WaiterApp.Services;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public partial class CartViewModel : ObservableObject
{
    private readonly ICartService _cart;
    private readonly IDialogService _dialog;

    [ObservableProperty] public partial ObservableCollection<CartLineItem> Items { get; set; } = new();

    [ObservableProperty] public partial bool IsEmpty { get; set; } = true;
    [ObservableProperty] public partial decimal TotalAmount { get; set; }

    [ObservableProperty] public partial string TableNumber { get; set; } = string.Empty;
    [ObservableProperty] public partial string GuestsText { get; set; } = string.Empty;
    [ObservableProperty] public partial string ValidationError { get; set; } = string.Empty;

    private Guid _operationId = Guid.Empty;

    public bool HasItems => !IsEmpty;
    public bool HasError => !string.IsNullOrWhiteSpace(ValidationError);

    public CartViewModel(ICartService cart, IDialogService dialog)
    {
        _cart = cart;
        _dialog = dialog;
        RefreshCart();
    }

    /// <summary>Перестроить UI-проекции из OrderItem сервиса. Вызывается из CartPage.OnAppearing.</summary>
    public void RefreshCart()
    {
        Items.Clear();
        foreach (var oi in _cart.Items)
            Items.Add(new CartLineItem(oi.OrderItemId, oi.DishName ?? "Блюдо", oi.Qty, oi.UnitPrice, oi.Notes, oi.Course, oi.Seat));
        
        RecomputeSummary();
    }

    private void RecomputeSummary()
    {
        IsEmpty = Items.Count == 0;
        TotalAmount = Items.Sum(x => x.TotalPrice);
        OnPropertyChanged(nameof(HasItems));
    }

    [RelayCommand]
    private void IncreaseQty(CartLineItem item)
    {
        var idx = Items.IndexOf(item);
        if (idx < 0) return;
        var newQty = item.Qty + 1;
        _cart.SetQty(item.OrderItemId, newQty);
        Items[idx] = item with { Qty = newQty };
        RecomputeSummary();
    }

    [RelayCommand]
    private void DecreaseQty(CartLineItem item)
    {
        if (item.Qty <= 1)
        {
            RemoveItem(item);
            return;
        }
        var idx = Items.IndexOf(item);
        if (idx < 0) return;
        var newQty = item.Qty - 1;
        _cart.SetQty(item.OrderItemId, newQty);
        Items[idx] = item with { Qty = newQty };
        RecomputeSummary();
    }

    [RelayCommand]
    private void RemoveItem(CartLineItem item)
    {
        _cart.Remove(item.OrderItemId);
        Items.Remove(item);
        RecomputeSummary();
    }

    [RelayCommand]
    private async Task CheckoutAsync()
    {
        SetValidationError(string.Empty);

        if (IsEmpty)
        {
            SetValidationError("Корзина пуста");
            return;
        }
        if (string.IsNullOrWhiteSpace(TableNumber))
        {
            SetValidationError("Укажите номер стола");
            return;
        }

        short? covers = short.TryParse(GuestsText, out var g) && g > 0 ? g : null;

        if (_operationId == Guid.Empty)
            _operationId = Guid.CreateVersion7();

        //var request = new CreateOrderRequest(
        //    OperationId: _operationId,
        //    Source: OrderSource.Hall,
        //    TableNumber: TableNumber.Trim(),
        //    Covers: covers,
        //    Items: _cart.Items.Select(oi => new CreateOrderItemRequest(
        //        oi.MenuItemId, oi.StationId, oi.UnitPrice, oi.Qty, oi.Course, oi.Seat, oi.Notes)).ToList());

        await _dialog.ShowAlertAsync(
            "Заказ сформирован", "Заказ сформирован");
    }

    private void SetValidationError(string message)
    {
        ValidationError = message;
        OnPropertyChanged(nameof(HasError));
    }
}