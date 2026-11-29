using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Infrastructure.Persistence.Helpers;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;


public class RecipeConfiguration : IEntityTypeConfiguration<Recipe>
{
    public void Configure(EntityTypeBuilder<Recipe> b)
    {
        var yieldUnit = b.HasEnumColumn(x => x.YieldUnit, "Recipe", maxLength: 8);

        b.Property(x => x.Yield).HasPrecision(8, 2);
        b.Property(x => x.SemiFinishedYield).HasPrecision(8, 2);
        b.Property(x => x.CreatedAt).HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnType("timestamptz");
        b.HasIndex(x => new { x.DishId, x.Version }).IsUnique();
        b.HasIndex(x => x.DishId).HasFilter("\"IsActive\" = true");
        b.HasOne(x => x.Dish).WithMany(x => x.Recipes).HasForeignKey(x => x.DishId);

        b.ToTable("Recipe", t => t.HasCheckConstraint(yieldUnit.CheckName, yieldUnit.CheckSql));
    }
}
