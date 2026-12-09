using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public class PreparationStationConfiguration : IEntityTypeConfiguration<PreparationStation>
{
    public void Configure(EntityTypeBuilder<PreparationStation> b)
    {
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.Code).IsUnique();

        b.ToTable("Station", t =>
        {
            t.HasCheckConstraint("ck_Station_Code", "\"Code\" <> ''");
            t.HasCheckConstraint("ck_Station_Name", "\"Name\" <> ''");
        });

        b.HasData(
            new PreparationStation { Id = 1, Code = "kitchen", Name = "Кухня" },
            new PreparationStation { Id = 2, Code = "bar", Name = "Бар" }
        );
    }
}