using Zeroconf;

namespace Restaurant.Client.Discovery;

public class ServerDiscoveryService : IServerDiscoveryService
{
    private const string ServiceType = "_restaurant._tcp.local.";
    private readonly IClientSettingsService _settings;

    private string? _cachedBaseUrl;
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public ServerDiscoveryService(IClientSettingsService settings)
    {
        _settings = settings;
    }

    public async Task EnsureDiscoveredAsync(CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(_cachedBaseUrl)) return;

        await _semaphore.WaitAsync(ct);
        try
        {
            if (!string.IsNullOrEmpty(_cachedBaseUrl)) return;

            var responses = await ZeroconfResolver.ResolveAsync(ServiceType, scanTime: TimeSpan.FromSeconds(2));

            if (responses.Any())
            {
                var resp = responses.First();
                var service = resp.Services.FirstOrDefault().Value;

                if (service is not null)
                {
                    var host = resp.IPAddress;
                    var port = service.Port;
                    var props = service.Properties;

                    _cachedBaseUrl = $"http://{host}:{port}/";

                    _settings.SaveServerUrl(_cachedBaseUrl);
                    var pointName = service.Properties
                            .SelectMany(p => p)
                            .FirstOrDefault(p => p.Key == "point_name").Value ?? "Unknown";

                    System.Diagnostics.Debug.WriteLine($"[mDNS] Сервер найден: {_cachedBaseUrl} (Точка: {pointName})");
                    return;
                }
            }

            _cachedBaseUrl = _settings.GetSavedServerUrl();

            if (string.IsNullOrEmpty(_cachedBaseUrl))
            {
                throw new InvalidOperationException("Сервер точки не найден в сети и не настроен вручную.");
            }

            System.Diagnostics.Debug.WriteLine($"[mDNS] Сервер не найден в сети, используется кэш: {_cachedBaseUrl}");
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public string GetBaseUrl()
    {
        return _cachedBaseUrl ?? _settings.GetSavedServerUrl()
            ?? throw new InvalidOperationException("URL сервера не инициализирован. Вызовите EnsureDiscoveredAsync() при старте.");
    }
}