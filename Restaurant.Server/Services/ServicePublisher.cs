using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Makaretu.Dns;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Restaurant.Infrastructure.Persistence;

namespace Restaurant.Server.Services;

public sealed class ServicePublisher(
    ILogger<ServicePublisher> logger,
    IConfiguration config,
    IServiceScopeFactory scopeFactory,
    IServer server,
    IHostApplicationLifetime lifetime) : BackgroundService
{
    private MulticastService? _mdns;
    private ServiceDiscovery? _sd;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Адреса Kestrel известны только после полного старта приложения
            var started = new TaskCompletionSource();
            using var registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
            await started.Task.WaitAsync(stoppingToken);

            var port = GetHttpPort();
            var (pointId, pointName) = await GetPointAsync(stoppingToken);

            var addresses = GetLanInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(IsLan)
                .ToList();

            if (addresses.Count == 0)
            {
                logger.LogWarning("Не найден адрес локальной сети, mDNS не запущен.");
                return;
            }

            _mdns = new MulticastService(nics =>
            {
                var lanIds = GetLanInterfaces().Select(n => n.Id).ToHashSet();
                return nics.Where(n => lanIds.Contains(n.Id));
            });
            _sd = new ServiceDiscovery(_mdns);

            // Имя экземпляра короткое и в ASCII: у метки DNS лимит 63 байта
            var profile = new ServiceProfile(
                $"restaurant-{pointId[^Math.Min(12, pointId.Length)..]}",
                "_restaurant._tcp",
                port,
                addresses);

            profile.AddProperty("point_id", pointId);
            profile.AddProperty("point_name", Uri.EscapeDataString(pointName));
            profile.AddProperty("version", "1.0");

            _sd.Advertise(profile);
            _mdns.Start();

            logger.LogInformation("mDNS опубликован: {Addresses}, порт {Port}, точка {PointName} ({PointId})",
                string.Join(", ", addresses), port, pointName, pointId);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // приложение останавливается
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Не удалось опубликовать mDNS. Будет работать только ручной ввод IP.");
        }
    }

    private ushort GetHttpPort()
    {
        var url = server.Features.Get<IServerAddressesFeature>()?.Addresses
            .FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Сервер не слушает HTTP.");

        return (ushort)BindingAddress.Parse(url).Port;
    }

    private async Task<(string Id, string Name)> GetPointAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var point = await db.Points.AsNoTracking()
            .OrderByDescending(p => p.IsActive)
            .ThenBy(p => p.Name)
            .FirstOrDefaultAsync(ct);

        if (point is not null)
            return (point.PointId.ToString(), point.Name);

        logger.LogWarning("Точка не найдена в БД, используются значения по умолчанию.");
        return (config["Point:Id"] ?? "unknown", Environment.MachineName);
    }

    // Физические сети со шлюзом: так отсекается vEthernet (WSL)
    private static IEnumerable<NetworkInterface> GetLanInterfaces() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n =>
            n.OperationalStatus == OperationalStatus.Up
            && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
            && n.GetIPProperties().GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork
                && !g.Address.Equals(IPAddress.Any)));

    private static bool IsLan(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 172 && b[1] is >= 16 and <= 31);
    }

    public override void Dispose()
    {
        _mdns?.Stop();
        _sd?.Dispose();
        _mdns?.Dispose();
        base.Dispose();
    }
}