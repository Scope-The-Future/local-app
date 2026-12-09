using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class StopListConfiguration : IEntityTypeConfiguration<StopList>
{
    public void Configure(EntityTypeBuilder<StopList> b)
    {
        b.HasKey(x => x.MenuItemId);
        b.Property(x => x.CreatedAt).HasColumnType("timestamptz");
        b.HasOne(x => x.MenuItem).WithOne().HasForeignKey<StopList>(x => x.MenuItemId).OnDelete(DeleteBehavior.Cascade);
        b.ToTable("StopList");
    }
}