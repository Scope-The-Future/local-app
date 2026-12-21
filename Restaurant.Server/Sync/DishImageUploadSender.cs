using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading.Channels;
using Google.Protobuf;
using Microsoft.Extensions.Options;
using Restaurant.Gateway.V1;

namespace Restaurant.Server.Sync;

/// <summary>Задание на загрузку фото блюда в облако (content — фото целиком).</summary>
public sealed record DishImageUploadJob(Guid DishId, string ImageKey, string ContentType, byte[] Content);

/// <summary>
/// Отправитель фото блюд в облако по WS: DishImageUploadStart → DishImageChunk(0..N,
/// ≤ 48 KiB) → DishImageUploadComplete → ждём DishImageUploadResult по request_id.
/// Контракт gateway-ws (menu_images.py): image_key без '/' и управляющих символов (≤255),
/// content_type image/jpeg|png|webp, чанк ≤ 48 KiB (лимит кадра 64 KiB), sha256 hex.
/// Результат прилетает кадром DishImageUploadResult (его прокидывает GatewayConnection
/// в CompleteResult). Отказ/таймаут — событие НЕ теряется локально (фото лежит в хранилище),
/// просто не появится в облаке: ретраим MaxAttempts раз и пишем error-лог.
/// </summary>
public sealed class DishImageUploadSender : BackgroundService
{
    private const int ChunkSize = 48 * 1024;               // IMAGE_CHUNK_MAX_BYTES шлюза по умолчанию
    private const int MaxImageBytes = 64 * 1024 * 1024;    // IMAGE_UPLOAD_MAX_BYTES шлюза (потолок)

    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/webp"
    };

    private readonly GatewayConnection _ws;
    private readonly SyncOptions _opt;
    private readonly ILogger<DishImageUploadSender> _log;
    private readonly Channel<DishImageUploadJob> _jobs = Channel.CreateUnbounded<DishImageUploadJob>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<string, TaskCompletionSource<DishImageUploadResult>> _pending = new();

    public DishImageUploadSender(
        GatewayConnection ws,
        IOptions<SyncOptions> opt,
        ILogger<DishImageUploadSender> log)
    {
        _ws = ws;
        _opt = opt.Value;
        _log = log;
    }

    /// <summary>Поставить фото в очередь (декоратор DishImageStoreWithCloudUpload).</summary>
    public void Enqueue(DishImageUploadJob job)
    {
        if (!_jobs.Writer.TryWrite(job))
            _log.LogError("Failed to enqueue dish image upload for {Dish}", job.DishId);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _log.LogInformation("DishImageUploadSender started");
        while (await _jobs.Reader.WaitToReadAsync(ct))
        {
            while (_jobs.Reader.TryRead(out var job))
            {
                for (var attempt = 1; attempt <= Math.Max(1, _opt.ImageUploadMaxAttempts); attempt++)
                {
                    try
                    {
                        if (await UploadAsync(job, ct)) break;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                    catch (Exception ex)
                    {
                        _log.LogError(ex, "Dish image upload failed unexpectedly: dish={Dish} key={Key}",
                            job.DishId, job.ImageKey);
                    }
                    if (attempt < Math.Max(1, _opt.ImageUploadMaxAttempts))
                        await Task.Delay(TimeSpan.FromSeconds(10 * attempt), ct);
                }
            }
        }
        _log.LogInformation("DishImageUploadSender stopped");
    }

    /// <summary>
    /// Одна попытка загрузки. false — шлюз отверг/таймаут/сокет закрыт. Публичный, чтобы
    /// тесты могли гонять протокол напрямую, минуя очередь.
    /// </summary>
    public async Task<bool> UploadAsync(DishImageUploadJob job, CancellationToken ct)
    {
        if (!AllowedContentTypes.Contains(job.ContentType))
        {
            _log.LogWarning("Dish image upload skipped: contentType {Type} not in jpeg/png/webp (dish={Dish})",
                job.ContentType, job.DishId);
            return false;
        }
        if (job.Content.Length == 0 || job.Content.Length > MaxImageBytes)
        {
            _log.LogWarning("Dish image upload skipped: size {Size} out of 1..{Max} bytes (dish={Dish})",
                job.Content.Length, MaxImageBytes, job.DishId);
            return false;
        }
        if (!IsValidImageKey(job.ImageKey))
        {
            _log.LogWarning("Dish image upload skipped: image_key '{Key}' forbidden (dish={Dish})",
                job.ImageKey, job.DishId);
            return false;
        }

        var requestId = Guid.NewGuid().ToString();
        var sha256 = Convert.ToHexString(SHA256.HashData(job.Content)).ToLowerInvariant();
        var waiter = new TaskCompletionSource<DishImageUploadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[requestId] = waiter;
        try
        {
            await _ws.SendFrameAsync(new Frame
            {
                DishImageUploadStart = new DishImageUploadStart
                {
                    RequestId = requestId,
                    DishId = job.DishId.ToString(),
                    ImageKey = job.ImageKey,
                    ContentType = job.ContentType,
                    TotalSize = (uint)job.Content.Length,
                    Sha256 = sha256
                }
            }, ct);

            for (uint index = 0, offset = 0;
                 offset < job.Content.Length;
                 index++, offset += ChunkSize)
            {
                var size = (int)Math.Min(ChunkSize, job.Content.Length - offset);
                await _ws.SendFrameAsync(new Frame
                {
                    DishImageChunk = new DishImageChunk
                    {
                        RequestId = requestId,
                        Index = index,
                        Data = ByteString.CopyFrom(job.Content, (int)offset, size)
                    }
                }, ct);
            }

            await _ws.SendFrameAsync(new Frame
            {
                DishImageUploadComplete = new DishImageUploadComplete { RequestId = requestId }
            }, ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _opt.ImageUploadResultTimeoutSec)));
            try { await waiter.Task.WaitAsync(timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                _log.LogWarning("Dish image upload timed out after {Sec}s: dish={Dish} key={Key}",
                    _opt.ImageUploadResultTimeoutSec, job.DishId, job.ImageKey);
                return false;
            }

            var result = waiter.Task.Result;
            if (result.Success)
            {
                _log.LogInformation("Dish image uploaded: dish={Dish} key={Key} bytes={Size} asset={Asset}",
                    job.DishId, job.ImageKey, result.SizeBytes, result.AssetId);
                return true;
            }

            _log.LogWarning("Dish image upload rejected by gateway: dish={Dish} key={Key} code={Code} msg={Msg}",
                job.DishId, job.ImageKey, result.ErrorCode, result.Message);
            return false;
        }
        finally
        {
            _pending.TryRemove(requestId, out _);
        }
    }

    /// <summary>Приём результата от GatewayConnection (кадр DishImageUploadResult).</summary>
    public void CompleteResult(DishImageUploadResult result)
    {
        if (_pending.TryRemove(result.RequestId, out var waiter))
            waiter.TrySetResult(result);
        else
            _log.LogDebug("DishImageUploadResult for unknown request {Id} (already finished?)", result.RequestId);
    }

    /// <summary>Валидация image_key по контракту шлюза (validate_image_key): 1..255, без
    /// '/', '\\', '..' и управляющих символов. Ключи LocalDishImageStore (sha256+ext) подходят.</summary>
    private static bool IsValidImageKey(string key)
        => !string.IsNullOrWhiteSpace(key)
           && key.Length <= 255
           && !key.Contains('/') && !key.Contains('\\') && !key.Contains("..")
           && !key.Any(char.IsControl);
}
