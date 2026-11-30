using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class OrderItemModifierConfiguration : IEntityTypeConfiguration<OrderItemModifier>
{
    public void Configure(EntityTypeBuilder<OrderItemModifier> b)
    {
        b.Property(x => x.PriceDelta).HasPrecision(10, 2);
        b.Property(x => x.Quantity).HasColumnType("smallint");
        b.HasIndex(x => x.OrderItemId);
        b.HasOne(x => x.OrderItem).WithMany(x => x.Modifiers).HasForeignKey(x => x.OrderItemId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.ModifierOption).WithMany().HasForeignKey(x => x.ModifierOptionId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable("OrderItemModifier");
    }
}
