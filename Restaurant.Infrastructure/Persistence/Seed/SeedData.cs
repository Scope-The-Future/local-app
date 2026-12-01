using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Seed;

// Контейнер seed-данных: десериализуется из встроенного seed_data.json
public sealed class SeedData
{
    public List<Menu> Menus { get; set; } = [];
    public List<Ingredient> Ingredients { get; set; } = [];
    public List<Dish> Dishes { get; set; } = [];
    public List<Recipe> Recipes { get; set; } = [];
    public List<RecipeLine> RecipeLines { get; set; } = [];
    public List<ModifierGroup> ModifierGroups { get; set; } = [];
    public List<ModifierOption> ModifierOptions { get; set; } = [];
    public List<DishModifierGroup> DishModifierGroups { get; set; } = [];
    public List<RestaurantTable> RestaurantTables { get; set; } = [];
}