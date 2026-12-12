using Restaurant.Mobile.WaiterApp.Models;

namespace Restaurant.Mobile.WaiterApp.Services;

internal sealed class NavigationStore : INavigationStore
{
    public DishSelection? SelectedDish { get; set; }
}