using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class DishConfiguration : IEntityTypeConfiguration<Dish>
{
    public void Configure(EntityTypeBuilder<Dish> b)
    {
        var itemType = b.HasEnumColumn(x => x.ItemType, "Dish");
        var station = b.HasEnumColumn(x => x.Station, "Dish");
        var status = b.HasEnumColumn(x => x.Status, "Dish");
        var vatRate = b.HasEnumColumn(x => x.VatRate, "Dish", maxLength: 8);
        var paymentSubject = b.HasEnumColumn(x => x.PaymentSubject, "Dish");

        b.Property(x => x.BasePrice).HasPrecision(10, 2);
        b.Property(x => x.AbvPercent).HasPrecision(4, 1);
        b.Property(x => x.AgeRestriction).HasColumnType("smallint");
        b.Property(x => x.CookTimeMin).HasColumnType("smallint");
        b.Property(x => x.UpdatedAt).HasColumnType("timestamptz");
        b.HasIndex(x => x.Code).IsUnique();

        b.ToTable("Dish", t =>
        {
            t.HasCheckConstraint(itemType.CheckName, itemType.CheckSql);
            t.HasCheckConstraint(station.CheckName, station.CheckSql);
            t.HasCheckConstraint(status.CheckName, status.CheckSql);
            t.HasCheckConstraint(vatRate.CheckName, vatRate.CheckSql);
            t.HasCheckConstraint(paymentSubject.CheckName, paymentSubject.CheckSql);
        });
    }
}
