using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Restaurant.Domain;

namespace Restaurant.Infrastructure.Persistence.Configurations;

public sealed class OutboxEventConfiguration : IEntityTypeConfiguration<OutboxEvent>
{
    public void Configure(EntityTypeBuilder<OutboxEvent> b)
    {
        b.ToTable("OutboxEvent");

        b.Property(x => x.OutboxEventId).HasColumnType("uuid");
        b.Property(x => x.Type).IsRequired().HasMaxLength(100);
        b.Property(x => x.DataJson).IsRequired();
        b.Property(x => x.OccurredAt).HasColumnType("timestamptz");
        b.Property(x => x.Status).HasConversion<int>().IsRequired();
        b.Property(x => x.Attempts).IsRequired();
        b.Property(x => x.NextAttemptAt).HasColumnType("timestamptz");
        b.Property(x => x.LastError).HasMaxLength(512);
        b.Property(x => x.SentAt).HasColumnType("timestamptz");

        // Pending = 0. Частичный индекс: только строки, ожидающие отправки.
        b.HasIndex(x => new { x.Status, x.NextAttemptAt, x.OccurredAt })
            .HasFilter("\"Status\" = 0");

        b.HasIndex(x => x.Status);
    }
}