using Restaurant.Mobile.WaiterApp.Models;

namespace Restaurant.Mobile.WaiterApp.Services;

public interface INavigationStore
{
    DishSelection? SelectedDish { get; set; }
}
