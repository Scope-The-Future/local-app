using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class ModifierGroupConfiguration : IEntityTypeConfiguration<ModifierGroup>
{
    public void Configure(EntityTypeBuilder<ModifierGroup> b)
    {
        b.Property(x => x.MinSelect).HasColumnType("smallint");
        b.Property(x => x.MaxSelect).HasColumnType("smallint");
        b.ToTable("ModifierGroup");
    }
}
