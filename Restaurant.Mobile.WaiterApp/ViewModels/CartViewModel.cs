using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Mobile.WaiterApp.Services;
using Restaurant.Mobile.WaiterApp.Models;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public partial class CartViewModel : ObservableObject
{
    private readonly ICartService _cart;
    private readonly IDialogService _dialogService;

    [ObservableProperty] public partial ObservableCollection<CartLineItem> Items { get; set; } = new();

    [ObservableProperty] public partial bool IsEmpty { get; set; }

    [ObservableProperty] public partial decimal TotalAmount { get; set; }

    public CartViewModel(ICartService cart, IDialogService dialogService)
    {
        _cart = cart;
        _dialogService = dialogService;
        RefreshCart();
    }

    public void RefreshCart()
    {
        Items.Clear();

        var rawItems = _cart.Items;

        // Заглушка
        if (rawItems.Count == 0)
        {
            Items.Add(new CartLineItem(Guid.NewGuid(), "Стейк Рибай", 2, 2500m, "Прожарка Medium, без перца", 1, null));
            Items.Add(new CartLineItem(Guid.NewGuid(), "Цезарь с курицей", 1, 650m, "Соус отдельно", null, 2));
            Items.Add(new CartLineItem(Guid.NewGuid(), "Лимонад Домашний", 3, 300m, null, null, null));
        }
        else
        {
            foreach (var item in rawItems)
            {
                Items.Add(new CartLineItem(
                    item.OrderItemId,
                    $"Блюдо ID: {item.MenuItemId.ToString()[..8]}", // Временное имя
                    item.Qty,
                    item.UnitPrice,
                    item.Notes,
                    item.Course,
                    item.Seat
                ));
            }
        }

        IsEmpty = Items.Count == 0;
        TotalAmount = Items.Sum(x => x.TotalPrice);
    }

    [RelayCommand]
    private void IncreaseQty(CartLineItem item)
    {
        _cart.SetQty(item.OrderItemId, item.Qty + 1);
        RefreshCart();
    }

    [RelayCommand]
    private void DecreaseQty(CartLineItem item)
    {
        if (item.Qty > 1)
        {
            _cart.SetQty(item.OrderItemId, item.Qty - 1);
            RefreshCart();
        }
        else
        {
            RemoveItemCommand.Execute(item);
        }
    }

    [RelayCommand]
    private void RemoveItem(CartLineItem item)
    {
        _cart.Remove(item.OrderItemId);
        RefreshCart();
    }

    [RelayCommand]
    private async Task CheckoutAsync()
    {
        if (IsEmpty) return;

        await _dialogService.ShowAlertAsync("Корзина", "Заказ отправлен на кухню!", "OK");
        Items.Clear();
        RefreshCart();
    }
}