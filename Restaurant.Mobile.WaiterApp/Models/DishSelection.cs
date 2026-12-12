using Restaurant.Contracts.Menu.DTO;
namespace Restaurant.Mobile.WaiterApp.Models;

public sealed record DishSelection(
    DishFullDto Dish,
    IReadOnlyList<ModifierGroupDto> ModifierGroups,
    decimal DisplayPrice,
    bool IsAvailable);
