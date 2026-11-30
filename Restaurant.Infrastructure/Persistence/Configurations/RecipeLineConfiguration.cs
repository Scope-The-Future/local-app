using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class RecipeLineConfiguration : IEntityTypeConfiguration<RecipeLine>
{
    public void Configure(EntityTypeBuilder<RecipeLine> b)
    {
        var unit = b.HasEnumColumn(x => x.Unit, "RecipeLine", maxLength: 8);

        b.HasKey(x => new { x.RecipeId, x.IngredientId });
        b.Property(x => x.Gross).HasPrecision(8, 2);
        b.Property(x => x.Net).HasPrecision(8, 2);
        b.HasIndex(x => x.RecipeId);
        b.HasIndex(x => x.IngredientId);
        b.HasOne(x => x.Recipe).WithMany(x => x.RecipeLines).HasForeignKey(x => x.RecipeId);
        b.HasOne(x => x.Ingredient).WithMany(x => x.RecipeLines).HasForeignKey(x => x.IngredientId)
            .OnDelete(DeleteBehavior.Restrict);

        b.ToTable("RecipeLine", t => t.HasCheckConstraint(unit.CheckName, unit.CheckSql));
    }
}
