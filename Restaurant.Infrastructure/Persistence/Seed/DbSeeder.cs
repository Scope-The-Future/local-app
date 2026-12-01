using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Infrastructure.Persistence.Seed;

// Сид тестовых данных. JSON встроен в сборку как embedded resource
public static class DbSeeder
{
    public static async Task SeedAsync(this AppDbContext db, CancellationToken ct = default)
    {
        if (await db.Menus.AnyAsync(ct)) return;

        var data = await LoadAsync(ct);

        db.Menus.AddRange(data.Menus);
        db.Ingredients.AddRange(data.Ingredients);
        db.Dishes.AddRange(data.Dishes);
        db.Recipes.AddRange(data.Recipes);
        db.RecipeLines.AddRange(data.RecipeLines);
        db.ModifierGroups.AddRange(data.ModifierGroups);
        db.ModifierOptions.AddRange(data.ModifierOptions);
        db.DishModifierGroups.AddRange(data.DishModifierGroups);
        db.RestaurantTables.AddRange(data.RestaurantTables);

        await db.SaveChangesAsync(ct);
    }
    private static readonly JsonSerializerOptions options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static async Task<SeedData> LoadAsync(CancellationToken ct)
    {
        var assembly = typeof(DbSeeder).Assembly;
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("seed_data.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                "Embedded seed_data.json not found. Add <EmbeddedResource Include=\"Seed\\seed_data.json\" /> to the Infrastructure.csproj.");

        await using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Cannot open embedded resource {name}.");

        

        return await JsonSerializer.DeserializeAsync<SeedData>(stream, options, ct)
            ?? throw new InvalidOperationException("seed_data.json is empty.");
    }
}