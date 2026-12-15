using Microsoft.EntityFrameworkCore;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence;

public sealed class AppDbContext : DbContext
{
    public DbSet<Point> Points => Set<Point>();
    public DbSet<Menu> Menus => Set<Menu>();
    public DbSet<Ingredient> Ingredients => Set<Ingredient>();
    public DbSet<Dish> Dishes => Set<Dish>();
    public DbSet<Recipe> Recipes => Set<Recipe>();
    public DbSet<RecipeLine> RecipeLines => Set<RecipeLine>();
    public DbSet<MenuOverride> MenuOverrides => Set<MenuOverride>();
    public DbSet<ModifierGroup> ModifierGroups => Set<ModifierGroup>();
    public DbSet<ModifierOption> ModifierOptions => Set<ModifierOption>();
    public DbSet<DishModifierGroup> DishModifierGroups => Set<DishModifierGroup>();
    public DbSet<RestaurantTable> RestaurantTables => Set<RestaurantTable>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<StopList> StopList => Set<StopList>();
    public DbSet<PreparationStation> PreparationStations => Set<PreparationStation>();

    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<IncomingUpdate> IncomingUpdates => Set<IncomingUpdate>();

    public DbSet<TableReservation> TableReservations { get; set; }
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}