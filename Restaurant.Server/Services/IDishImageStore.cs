namespace Restaurant.Server.Services;

public interface IDishImageStore
{
    /// <summary>Сохранить поток фото, вернуть ключ (имя файла). null/пустой поток → null.</summary>
    Task<string?> SaveAsync(Stream content, string contentType, CancellationToken ct);
}