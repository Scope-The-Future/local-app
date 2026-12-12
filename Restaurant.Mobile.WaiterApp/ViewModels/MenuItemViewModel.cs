using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Mobile.WaiterApp.Models;
using Restaurant.Mobile.WaiterApp.Services;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class MenuItemViewModel : ObservableObject
{
    private readonly ICartService _cart;
    private readonly INavigationStore _navStore;

    public Guid DishId { get; }
    public string Name { get; }
    public string? Description { get; }
    public decimal Price { get; }

    public MenuItemType ItemType { get; }
    public Station Station { get; }
    public string Category { get; }

    public DishFullDto Dish { get; }
    public IReadOnlyList<ModifierGroupDto> ModifierGroups { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddToCartCommand))]
    public partial bool IsAvailable { get; set; }

    public MenuItemViewModel(
        DishFullDto dish,
        IReadOnlyList<ModifierGroupDto> modifierGroups,
        decimal? localPrice,
        bool isAvailable,
        ICartService cart,
        INavigationStore navStore)
    {
        _cart = cart;
        _navStore = navStore;
        Dish = dish;
        ModifierGroups = modifierGroups;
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

    /// <summary>Быстрое добавление в корзину (1 шт, без модификаторов). Отключено на стоп-листе.</summary>
    [RelayCommand(CanExecute = nameof(CanAddToCart))]
    private void AddToCart() => _cart.Add(DishId, Station, Price, qty: 1, course: null, seat: null, notes: null, dishName: Name);

    private bool CanAddToCart() => IsAvailable;

    /// <summary>
    /// Переход на страницу деталей: кладём полное DTO + модификаторы в INavigationStore,
    /// затем навигируемся. Страница деталей читает данные из стора — запроса к серверу нет.
    /// </summary>
    [RelayCommand]
    private Task OpenDetailsAsync()
    {
        _navStore.SelectedDish = new DishSelection(Dish, ModifierGroups, Price, IsAvailable);
        return Shell.Current.GoToAsync("dishdetail");
    }
}