using Restaurant.Server.Sync;

namespace Restaurant.Server.Services;

/// <summary>
/// Декоратор IDishImageStore: после локального сохранения фото ставит его в очередь
/// загрузки в облако (DishImageUploadSender). Раньше фото блюда оставалось только на
/// точке — сайт не видел картинки, хотя контракт загрузки (dish_image_upload_start/
/// chunk/complete) существовал и шлюз его ждал.
/// Буферизуем поток ОДИН раз (фото — сотни KB): inner получает MemoryStream, копия
/// уходит в очередь. Отказ/отсечение очереди НЕ валит сохранение — ключ возвращается,
/// загрузка просто не случится (sender ретраит и логирует сам).
/// </summary>
public sealed class DishImageStoreWithCloudUpload : IDishImageStore
{
    private readonly IDishImageStore _inner;
    private readonly DishImageUploadSender _uploader;
    private readonly ILogger<DishImageStoreWithCloudUpload> _log;

    public DishImageStoreWithCloudUpload(
        IDishImageStore inner,
        DishImageUploadSender uploader,
        ILogger<DishImageStoreWithCloudUpload> log)
    {
        _inner = inner;
        _uploader = uploader;
        _log = log;
    }

    public async Task<string?> SaveAsync(Guid dishId, Stream content, string contentType, CancellationToken ct)
    {
        if (content is null || content.CanRead == false) return null;

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0) return null;

        var key = await _inner.SaveAsync(dishId, new MemoryStream(buffer.ToArray()), contentType, ct);
        if (key is null) return null;

        try
        {
            _uploader.Enqueue(new DishImageUploadJob(dishId, key, contentType, buffer.ToArray()));
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to enqueue cloud upload for dish image {Key} (saved locally)", key);
        }
        return key;
    }
}
