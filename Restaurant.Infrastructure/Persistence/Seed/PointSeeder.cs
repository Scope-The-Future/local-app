using Restaurant.Domain;
using Microsoft.EntityFrameworkCore;

namespace Restaurant.Infrastructure.Persistence.Seed;

public static class PointSeeder
{
    public static async Task SeedPointAsync(this AppDbContext db, CancellationToken ct = default)
    {
        if (await db.Points.AnyAsync(ct)) return;

        db.Points.Add(new Point
        {
            PointId = Guid.CreateVersion7(),
            Code = "TEST-001",
            Name = "Test Point",
            LegalEntity = "Test LLC",
            Timezone = "Europe/Moscow",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            GatewayWsUrl = null,
            FleetSyncBaseUrl = null,
            PointToken = null,
            PushToken = null,
        });

        await db.SaveChangesAsync(ct);
    }
}