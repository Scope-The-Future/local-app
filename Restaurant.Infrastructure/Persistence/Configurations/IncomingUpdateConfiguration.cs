using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public sealed class IncomingUpdateConfiguration : IEntityTypeConfiguration<IncomingUpdate>
{
    public void Configure(EntityTypeBuilder<IncomingUpdate> b)
    {
        b.ToTable("IncomingUpdate");

        b.Property(x => x.IncomingUpdateId).ValueGeneratedOnAdd();

        b.Property(x => x.UpdateId);
        b.Property(x => x.Kind).IsRequired().HasMaxLength(32);
        b.Property(x => x.ReceivedAt).HasColumnType("timestamptz");
        b.Property(x => x.AppliedAt).HasColumnType("timestamptz");
        b.Property(x => x.Status).IsRequired().HasMaxLength(32);
        b.Property(x => x.LastError).HasMaxLength(512);

        // Частичный unique-индекс: только для строк с непустым update_id.
        b.HasIndex(x => x.UpdateId).IsUnique().HasFilter("\"UpdateId\" IS NOT NULL");
    }
}