using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;
using Restaurant.Infrastructure.Persistence.Helpers;

namespace Restaurant.Infrastructure.Persistence.Configurations;


public class MenuConfiguration : IEntityTypeConfiguration<Menu>
{
    public void Configure(EntityTypeBuilder<Menu> b)
    {
        var status = b.HasEnumColumn(x => x.Status, "Menu");
        b.ToTable("Menu", t => t.HasCheckConstraint(status.CheckName, status.CheckSql));
    }
}
