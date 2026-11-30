using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;


public class IngredientConfiguration : IEntityTypeConfiguration<Ingredient>
{
    public void Configure(EntityTypeBuilder<Ingredient> b)
    {
        var kind = b.HasEnumColumn(x => x.Kind, "Ingredient");
        var unit = b.HasEnumColumn(x => x.Unit, "Ingredient", maxLength: 8);

        b.Property(x => x.ProteinPer100).HasPrecision(6, 2);
        b.Property(x => x.FatPer100).HasPrecision(6, 2);
        b.Property(x => x.CarbsPer100).HasPrecision(6, 2);
        b.Property(x => x.KcalPer100).HasPrecision(6, 1);
        b.Property(x => x.UpdatedAt).HasColumnType("timestamptz");

        b.ToTable("Ingredient", t =>
        {
            t.HasCheckConstraint(kind.CheckName, kind.CheckSql);
            t.HasCheckConstraint(unit.CheckName, unit.CheckSql);
        });
    }
}
