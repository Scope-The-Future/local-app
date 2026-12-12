using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Mobile.WaiterApp.Services;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class MenuItemViewModel : ObservableObject
{
    private readonly ICartService _cart;

    public Guid DishId { get; }
    public string Name { get; }
    public string? Description { get; }
    public decimal Price { get; }

    public MenuItemType ItemType { get; }
    public Station Station { get; }
    public string Category { get; }

    public DishFullDto Dish { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddToCartCommand))]
    public partial bool IsAvailable { get; set; }

    public MenuItemViewModel(DishFullDto dish, decimal? localPrice, bool isAvailable, ICartService cart)
    {
        _cart = cart;
        Dish = dish;
        DishId = dish.DishId;
        Name = dish.Name;
        Description = dish.Description;
        Price = localPrice ?? dish.BasePrice;
        ItemType = dish.ItemType;
        Station = dish.Station;
        Category = dish.Category;
        IsAvailable = isAvailable;
    }

    public string PriceDisplay => $"{Price:0.##} ₽";

    /// <summary>Быстрое добавление в корзину. Отключено, если блюдо в стоп-листе.</summary>
    [RelayCommand(CanExecute = nameof(CanAddToCart))]
    private void AddToCart() => _cart.Add(DishId, 1);

    private bool CanAddToCart() => IsAvailable;

    /// <summary>
    /// Переход на страницу деталей: кладём полное DTO блюда в INavigationStore,
    /// затем навигируемся. Страница деталей читает данные из стора — запроса к серверу нет.
    /// </summary>
    [RelayCommand]
    private Task OpenDetailsAsync()
    {
        //_navStore.SelectedDish = new DishSelection(Dish, Price, IsAvailable);
        return Shell.Current.GoToAsync("dishdetail");
    }
}