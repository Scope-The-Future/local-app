using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Orders.Refit;
using Restaurant.Mobile.WaiterApp.Models;
using Restaurant.Mobile.WaiterApp.Services;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public partial class CartViewModel : ObservableObject
{
    private readonly ICartService _cart;
    private readonly IDialogService _dialog;
    private readonly IOrderApi _orders;

    [ObservableProperty] public partial ObservableCollection<CartLine> Items { get; set; } = new();

    [ObservableProperty] public partial bool IsEmpty { get; set; } = true;
    [ObservableProperty] public partial decimal TotalAmount { get; set; }

    [ObservableProperty] public partial string TableNumber { get; set; } = string.Empty;
    [ObservableProperty] public partial string GuestsText { get; set; } = string.Empty;
    [ObservableProperty] public partial string ValidationError { get; set; } = string.Empty;

    private Guid _operationId = Guid.Empty;

    public bool HasItems => !IsEmpty;
    public bool HasError => !string.IsNullOrWhiteSpace(ValidationError);

    public CartViewModel(ICartService cart, IDialogService dialog, IOrderApi orders)
    {
        _cart = cart;
        _dialog = dialog;
        _orders = orders;
        RefreshCart();
    }

    public void RefreshCart()
    {
        Items.Clear();
        foreach (var line in _cart.Items)
            Items.Add(line);

        RecomputeSummary();
    }

    private void RecomputeSummary()
    {
        IsEmpty = Items.Count == 0;
        TotalAmount = Items.Sum(x => x.TotalPrice);
        OnPropertyChanged(nameof(HasItems));
    }

    [RelayCommand]
    private void IncreaseQty(CartLine item)
    {
        var idx = Items.IndexOf(item);
        if (idx < 0) return;
        var newQty = item.Qty + 1;
        _cart.SetQty(item.LineId, newQty);
        Items[idx] = item with { Qty = newQty };
        RecomputeSummary();
    }

    [RelayCommand]
    private void DecreaseQty(CartLine item)
    {
        if (item.Qty <= 1)
        {
            RemoveItem(item);
            return;
        }
        var idx = Items.IndexOf(item);
        if (idx < 0) return;
        var newQty = item.Qty - 1;
        _cart.SetQty(item.LineId, newQty);
        Items[idx] = item with { Qty = newQty };
        RecomputeSummary();
    }

    [RelayCommand]
    private void RemoveItem(CartLine item)
    {
        _cart.Remove(item.LineId);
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

        string cleanTableNumber = TableNumber.Trim();
        if (string.IsNullOrWhiteSpace(cleanTableNumber))
        {
            SetValidationError("Укажите номер стола");
            return;
        }

        short? covers = short.TryParse(GuestsText, out var g) && g > 0 ? g : null;

        if (_operationId == Guid.Empty)
            _operationId = Guid.CreateVersion7();

        var request = _cart.BuildCreateRequest(_operationId, cleanTableNumber, covers);

        var resp = await _orders.CreateAsync(request);

        if (!resp.IsSuccessStatusCode)
        {
            // Читаем реальное сообщение от сервера (например: "Table '99' not found.")
            string serverMessage = resp.Error?.Message ?? resp.ReasonPhrase ?? "Неизвестная ошибка сервера";

            // Если сервер вернул 404, значит стол или блюдо не найдены. Делаем сообщение понятным.
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                SetValidationError($"Стол не найден: проверьте номер. ({serverMessage})");
            }
            else
            {
                SetValidationError($"Ошибка отправки: {serverMessage}");
            }
            return;
        }

        var createdOrder = resp.Content;

        // Очищаем корзину и поля ввода для следующего заказа
        _cart.Clear();
        RefreshCart();
        TableNumber = string.Empty;
        GuestsText = string.Empty;
        _operationId = Guid.Empty; // Сбрасываем для следующего нового заказа

        await _dialog.ShowAlertAsync("Успех", $"Заказ №{createdOrder.Number} успешно отправлен на кухню!");
    }

    private void SetValidationError(string message)
    {
        ValidationError = message;
        OnPropertyChanged(nameof(HasError));
    }
}