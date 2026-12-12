using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Mobile.WaiterApp.Services;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class MenuItemViewModel : ObservableObject
{
    private readonly ICartService _cart;

    public Guid DishId { get; }
    public string Name { get; }
    public string? Description { get; }
    public decimal Price { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddToCartCommand))]
    private partial bool IsAvailable { get; set; }

    public MenuItemViewModel(DishFullDto dish, decimal? localPrice, bool isAvailable, ICartService cart)
    {
        _cart = cart;
        DishId = dish.DishId;
        Name = dish.Name;
        Description = dish.Description;
        Price = localPrice ?? dish.BasePrice;
        IsAvailable = isAvailable;
    }

    public string PriceDisplay => $"{Price:0.##} ₽";

    /// <summary>Быстрое добавление в корзину. Отключено, если блюдо в стоп-листе.</summary>
    [RelayCommand(CanExecute = nameof(CanAddToCart))]
    private void AddToCart() => _cart.Add(DishId, 1);

    private bool CanAddToCart() => IsAvailable;

    /// <summary>Переход на подробную страницу блюда. Сама страница — заглушка.</summary>
    [RelayCommand]
    private Task OpenDetailsAsync()
        => Shell.Current.GoToAsync($"dishdetail?dishId={DishId}");
}