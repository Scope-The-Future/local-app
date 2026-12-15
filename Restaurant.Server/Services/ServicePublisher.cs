using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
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
            // 1. Ждем полного старта приложения, чтобы Kestrel привязал порты
            var started = new TaskCompletionSource();
            using var registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
            await started.Task.WaitAsync(stoppingToken);

            var port = GetHttpPort();
            var (pointId, pointName) = await GetPointAsync(stoppingToken);

            // 2. Получаем ТОЛЬКО реальные LAN-адреса
            var lanInterfaces = GetLanInterfaces().ToList();
            var addresses = lanInterfaces
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(IsLan)
                .Distinct()
                .ToList();

            if (addresses.Count == 0)
            {
                logger.LogWarning("Не найден адрес локальной сети (LAN), mDNS не запущен.");
                return;
            }

            logger.LogInformation("Найдены LAN-адреса для mDNS: {Addresses}", string.Join(", ", addresses));

            // 3. Фильтруем интерфейсы для MulticastService, чтобы не спамить в виртуальные сети
            var lanIds = lanInterfaces.Select(n => n.Id).ToHashSet();
            _mdns = new MulticastService(nics => nics.Where(n => lanIds.Contains(n.Id)).ToList());
            _sd = new ServiceDiscovery(_mdns);

            // 4. Формируем безопасное ASCII-имя для mDNS (макс 63 байта, только буквы и цифры)
            var safeName = Regex.Replace(pointName, @"[^a-zA-Z0-9]", "");
            var shortId = pointId.Length > 8 ? pointId[^8..] : pointId;
            var instanceName = $"restaurant-{safeName}-{shortId}";

            var profile = new ServiceProfile(instanceName, "_restaurant._tcp", port, addresses);

            // 5. В TXT-запись кладем оригинальное (в том числе кириллическое) имя
            profile.AddProperty("point_id", pointId);
            profile.AddProperty("point_name", pointName);
            profile.AddProperty("version", "1.0");

            _sd.Advertise(profile);
            _mdns.Start();

            logger.LogInformation("✓ mDNS опубликован: {Addresses}, порт {Port}, точка {PointName} ({PointId})",
                string.Join(", ", addresses), port, pointName, pointId);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Корректная остановка приложения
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
            ?? throw new InvalidOperationException("Сервер не слушает HTTP (http://).");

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

    // Отбираем только физические сети (Ethernet/Wi-Fi), которые находятся "Up" и имеют шлюз (отсекает WSL/Docker/VPN)
    private static IEnumerable<NetworkInterface> GetLanInterfaces() =>
        NetworkInterface.GetAllNetworkInterfaces().Where(n =>
            n.OperationalStatus == OperationalStatus.Up
            && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
            && n.GetIPProperties().GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork
                && !g.Address.Equals(IPAddress.Any)));

    // Проверяем, что IP является приватным (RFC 1918)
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