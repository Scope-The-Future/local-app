using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;


public class ModifierOptionConfiguration : IEntityTypeConfiguration<ModifierOption>
{
    public void Configure(EntityTypeBuilder<ModifierOption> b)
    {
        b.Property(x => x.PriceDelta).HasPrecision(10, 2);
        b.HasIndex(x => x.ModifierGroupId);
        b.HasOne(x => x.Group).WithMany(x => x.Options).HasForeignKey(x => x.ModifierGroupId);
        b.ToTable("ModifierOption");
    }
}
