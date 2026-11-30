using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> b)
    {
        b.Property(x => x.UnitPrice).HasPrecision(10, 2);
        b.Property(x => x.LineTotal).HasPrecision(10, 2);
        b.Property(x => x.Quantity).HasColumnType("smallint");
        b.HasIndex(x => x.OrderId);
        b.HasIndex(x => x.DishId);
        b.HasOne(x => x.Order).WithMany(x => x.Items).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Dish).WithMany().HasForeignKey(x => x.DishId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable("OrderItem");
    }
}
