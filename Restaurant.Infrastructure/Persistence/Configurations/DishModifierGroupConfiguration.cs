using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class DishModifierGroupConfiguration : IEntityTypeConfiguration<DishModifierGroup>
{
    public void Configure(EntityTypeBuilder<DishModifierGroup> b)
    {
        b.ToTable("DishModifierGroup");
        b.HasKey(x => new { x.DishId, x.ModifierGroupId });
        b.HasOne(x => x.Dish).WithMany(x => x.DishModifierGroups).HasForeignKey(x => x.DishId);
        b.HasOne(x => x.ModifierGroup).WithMany(x => x.DishModifierGroups).HasForeignKey(x => x.ModifierGroupId);
    }
}
