using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> b)
    {
        var type = b.HasEnumColumn(x => x.Type, "Order");
        var status = b.HasEnumColumn(x => x.Status, "Order");

        b.Property(x => x.TotalAmount).HasPrecision(10, 2);
        b.Property(x => x.ItemsCount).HasColumnType("smallint");
        b.Property(x => x.CreatedAt).HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnType("timestamptz");
        b.Property(x => x.ClosedAt).HasColumnType("timestamptz");
        b.HasIndex(x => x.Number).IsUnique();
        b.HasIndex(x => new { x.Status, x.CreatedAt });
        b.HasIndex(x => x.TableId);
        b.HasOne(x => x.Table).WithMany().HasForeignKey(x => x.TableId).OnDelete(DeleteBehavior.Restrict);

        b.ToTable("Order", t =>
        {
            t.HasCheckConstraint(type.CheckName, type.CheckSql);
            t.HasCheckConstraint(status.CheckName, status.CheckSql);
        });
    }
}
