using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> b)
    {
        var source = b.HasEnumColumn(x => x.Source, "Order");
        var status = b.HasEnumColumn(x => x.Status, "Order");

        b.Property(x => x.Covers).HasColumnType("smallint");
        b.Property(x => x.TotalAmount).HasPrecision(10, 2);
        b.Property(x => x.CreatedAt).HasColumnType("timestamptz");
        b.Property(x => x.ClosedAt).HasColumnType("timestamptz");

        b.HasIndex(x => x.Number).IsUnique();                // per-point последовательность
        b.HasIndex(x => x.OperationId).IsUnique();           // идемпотентность создания (повтор = дубль)
        b.HasIndex(x => x.Status);                           // фильтр активных заказов
        b.HasIndex(x => x.TableId);
        b.HasIndex(x => new { x.Status, x.CreatedAt });      // выборка/очередь по статусу

        b.HasOne(x => x.Table).WithMany().HasForeignKey(x => x.TableId).OnDelete(DeleteBehavior.Restrict);

        b.ToTable("Order", t =>
        {
            t.HasCheckConstraint(source.CheckName, source.CheckSql);
            t.HasCheckConstraint(status.CheckName, status.CheckSql);
            t.HasCheckConstraint("ck_Order_Number", "\"Number\" > 0");
            t.HasCheckConstraint("ck_Order_TotalAmount", "\"TotalAmount\" >= 0");
            t.HasCheckConstraint("ck_Order_ClosedAt", "\"ClosedAt\" IS NULL OR \"ClosedAt\" >= \"CreatedAt\"");
        });
    }
}