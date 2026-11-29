using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;


public class MenuOverrideConfiguration : IEntityTypeConfiguration<MenuOverride>
{
    public void Configure(EntityTypeBuilder<MenuOverride> b)
    {
        b.ToTable("MenuOverride");
        b.HasKey(x => x.DishId);
        b.Property(x => x.LocalPrice).HasPrecision(10, 2);
        b.Property(x => x.UpdatedAt).HasColumnType("timestamptz");
        b.HasOne(x => x.Dish).WithOne(x => x.MenuOverride).HasForeignKey<MenuOverride>(x => x.DishId);
    }
}
