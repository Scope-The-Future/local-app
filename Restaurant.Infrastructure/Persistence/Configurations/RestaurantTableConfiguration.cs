using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class RestaurantTableConfiguration : IEntityTypeConfiguration<RestaurantTable>
{
    public void Configure(EntityTypeBuilder<RestaurantTable> b)
    {
        b.Property(x => x.Capacity).HasColumnType("smallint");
        b.Property(x => x.UpdatedAt).HasColumnType("timestamptz");
        b.HasIndex(x => x.Number).IsUnique();
        b.ToTable("RestaurantTable");
    }
}
