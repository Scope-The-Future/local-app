namespace Restaurant.Client.Discovery;

public interface IServerDiscoveryService
{
    /// <summary>
    /// Пытается найти сервер в сети. Если находит — сохраняет и кэширует.
    /// Если не находит — использует ранее сохраненный URL.
    /// </summary>
    Task EnsureDiscoveredAsync(CancellationToken ct = default);

    /// <summary>
    /// Возвращает базовый URL синхронно (использует кэш). 
    /// Бросает исключение, если URL так и не был определен.
    /// </summary>
    string GetBaseUrl();
}
