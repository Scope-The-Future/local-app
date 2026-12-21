using System.Security.Cryptography;

namespace Restaurant.Server.Services;

public sealed class LocalDishImageStore : IDishImageStore
{
    private readonly string _root;
    private readonly ILogger<LocalDishImageStore> _log;

    public LocalDishImageStore(IConfiguration cfg, ILogger<LocalDishImageStore> log)
    {
        // По умолчанию wwwroot/dish-images (если wwwroot нет — создастся при сохранении).
        _root = cfg["DishImages:Root"]
            ?? Path.Combine(AppContext.BaseDirectory, "wwwroot", "dish-images");
        _log = log;
    }

    public async Task<string?> SaveAsync(Guid dishId, Stream content, string contentType, CancellationToken ct)
    {
        if (content is null || content.CanRead == false) return null;

        // SHA-256 — читаем поток один раз в MemoryStream (фото блюда — десятки/сотни KB, не проблема).
        // Заодно получаем массив байт для записи и не читаем поток дважды.
        using var sha = SHA256.Create();
        using var mem = new MemoryStream();
        await content.CopyToAsync(mem, ct);
        if (mem.Length == 0) return null;

        mem.Position = 0;
        var hash = await sha.ComputeHashAsync(mem, ct);
        var ext = ExtensionFor(contentType);
        var key = Convert.ToHexString(hash).ToLowerInvariant() + ext;
        var path = Path.Combine(_root, key);

        Directory.CreateDirectory(_root);
        await using (var fs = File.Create(path))
        {
            mem.Position = 0;
            await mem.CopyToAsync(fs, ct);
        }
        _log.LogInformation("Dish image saved: {Key} ({Bytes} bytes)", key, mem.Length);
        return key;
    }

    private static string ExtensionFor(string? contentType) => contentType?.ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        _ => ".jpg",
    };
}
