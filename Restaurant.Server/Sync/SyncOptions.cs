namespace Restaurant.Server.Sync;

public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    /// <summary>Размер пакета для POST /api/v1/outbox. Лимит контракта — 100.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>Период страховочной отправки, сек</summary>
    public int SyncIntervalSec { get; set; } = 5;

    /// <summary>Таймаут на рукопожатие WS (hello -> hello_ok), сек. По контракту — 10.</summary>
    public int HandshakeTimeoutSec { get; set; } = 10;

    /// <summary>Сколько heartbeat-интервалов молчать, прежде чем считать соединение мёртвым. По контракту — 3.</summary>
    public int HeartbeatTimeoutMultiplier { get; set; } = 3;

    /// <summary>Таймаут HTTP-запроса к Fleet Sync REST, сек</summary>
    public int HttpTimeoutSec { get; set; } = 30;

    /// <summary>Базовая задержка backoff для reconnect WS, сек</summary>
    public int ReconnectMinSec { get; set; } = 1;

    /// <summary>Потолок backoff для reconnect WS, сек</summary>
    public int ReconnectMaxSec { get; set; } = 60;

    /// <summary>Таймаут ожидания DishImageUploadResult на одно фото, сек</summary>
    public int ImageUploadResultTimeoutSec { get; set; } = 60;

    /// <summary>Попыток загрузки одного фото (потом error-лог; файл остаётся на точке)</summary>
    public int ImageUploadMaxAttempts { get; set; } = 3;
}
