using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> b)
    {
        var status = b.HasEnumColumn(x => x.Status, "OrderItem");

        b.Property(x => x.StationId).HasColumnType("smallint");
        b.Property(x => x.Seat).HasColumnType("smallint");
        b.Property(x => x.UnitPrice).HasPrecision(10, 2);
        b.Property(x => x.AcceptedAt).HasColumnType("timestamptz");
        b.Property(x => x.ReadyAt).HasColumnType("timestamptz");
        b.Property(x => x.ServedAt).HasColumnType("timestamptz");
        b.Property(x => x.CancelledAt).HasColumnType("timestamptz");
        b.Property(x => x.CreatedAt).HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnType("timestamptz");

        b.HasIndex(x => x.OrderId);
        b.HasIndex(x => x.MenuItemId);
        b.HasIndex(x => x.StationId);
        b.HasIndex(x => new { x.StationId, x.Status, x.Course, x.CreatedAt });
        b.HasIndex(x => x.OperationId).IsUnique().HasFilter("\"OperationId\" IS NOT NULL");

        b.HasOne(x => x.Order).WithMany(x => x.Items).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.MenuItem).WithMany().HasForeignKey(x => x.MenuItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Station).WithMany().HasForeignKey(x => x.StationId).OnDelete(DeleteBehavior.Restrict);

        b.ToTable("OrderItem", t =>
        {
            t.HasCheckConstraint(status.CheckName, status.CheckSql);
            t.HasCheckConstraint("ck_OrderItem_Qty", "\"Qty\" > 0");
            t.HasCheckConstraint("ck_OrderItem_UnitPrice", "\"UnitPrice\" >= 0");
        });
    }
}