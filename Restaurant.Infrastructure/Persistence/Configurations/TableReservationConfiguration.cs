using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public sealed class TableReservationConfiguration : IEntityTypeConfiguration<TableReservation>
{
    public void Configure(EntityTypeBuilder<TableReservation> b)
    {
        b.ToTable("TableReservations");

        b.Property(r => r.TableReservationId).ValueGeneratedNever();

        b.Property(r => r.RestaurantTableId).IsRequired();
        b.Property(r => r.StartsAt).IsRequired();
        b.Property(r => r.EndsAt).IsRequired();
        b.Property(r => r.DurationMinutes).IsRequired();

        b.Property(r => r.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        b.Property(r => r.OperationId).IsRequired();
        b.Property(r => r.CreatedAt).IsRequired();
        b.Property(r => r.UpdatedAt).IsRequired();

        b.HasOne(r => r.Table)
            .WithMany()
            .HasForeignKey(r => r.RestaurantTableId)
            .OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(r => r.OperationId).IsUnique();

        b.HasIndex(r => new { r.RestaurantTableId, r.StartsAt });
    }
}