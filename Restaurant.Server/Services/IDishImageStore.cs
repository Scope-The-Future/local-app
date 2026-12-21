namespace Restaurant.Server.Services;

public interface IDishImageStore
{
    /// <summary>Сохранить поток фото, вернуть ключ (имя файла). null/пустой поток → null.
    /// dish_id — контекст (декоратор DishImageStoreWithCloudUpload ставит фото в очередь
    /// загрузки в облако, а DishImageUploadStart требует dish_id); само хранилище может его
    /// игнорировать (контентная адресация).</summary>
    Task<string?> SaveAsync(Guid dishId, Stream content, string contentType, CancellationToken ct);
}
