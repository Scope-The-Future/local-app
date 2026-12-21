using Google.Protobuf;
using Restaurant.Gateway.V1;
using Restaurant.Server.Sync;

namespace Restaurant.Server.Tests.Sockets;

/// <summary>
/// Загрузка фото блюд в облако: DishImageUploadStart → Chunk(0..N, ≤48 KiB) → Complete →
/// Result. Проверяем протокол кадр-в-кадр против контракта gateway-ws (menu_images.py).
/// </summary>
public sealed class DishImageUploadTests
{
    private static async Task<(FakeGateway Gateway, SyncSocketSut Sut)> StartAsync()
    {
        var gateway = new FakeGateway();
        await gateway.StartAsync();
        var sut = new SyncSocketSut(gateway);
        await sut.StartAsync();
        await sut.WaitConnectedAsync(TimeSpan.FromSeconds(10));
        return (gateway, sut);
    }

    private static byte[] ImageBytes(int size)
    {
        var bytes = new byte[size];
        new Random(42).NextBytes(bytes);
        return bytes;
    }

    private static async Task ReplyResultAsync(FakeGateway gateway, string requestId, bool success,
        string errorCode = "", string message = "")
        => await gateway.SendFrameAsync(new Frame
        {
            DishImageUploadResult = new DishImageUploadResult
            {
                RequestId = requestId,
                Success = success,
                ErrorCode = errorCode,
                Message = message,
                AssetId = success ? "asset-1" : "",
                SizeBytes = success ? 100u : 0u
            }
        });

    [Fact]
    public async Task Upload_SendsStartChunksComplete_InOrder_AndAcceptsResult()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var content = ImageBytes(100_000);      // 100 KB → 3 чанка: 48K + 48K + 1696
        var dishId = Guid.NewGuid();
        var job = new DishImageUploadJob(dishId, "abc123.jpg", "image/jpeg", content);

        var upload = sut.UploadSender.UploadAsync(job, CancellationToken.None);

        // Start: полный заголовок по контракту (dish_id, image_key, content_type, total_size, sha256).
        var startFrame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.DishImageUploadStart, TimeSpan.FromSeconds(15));
        var start = startFrame.DishImageUploadStart;
        Assert.Equal(dishId.ToString(), start.DishId);
        Assert.Equal("abc123.jpg", start.ImageKey);
        Assert.Equal("image/jpeg", start.ContentType);
        Assert.Equal((uint)content.Length, start.TotalSize);
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();
        Assert.Equal(sha, start.Sha256);

        // Чанки: по порядку, каждый ≤ 48 KiB, вместе — ровно исходный файл.
        var chunks = new List<DishImageChunk>();
        for (var i = 0; i < 3; i++)
        {
            var frame = await gateway.WaitReceivedAsync(
                f => f.BodyCase == Frame.BodyOneofCase.DishImageChunk, TimeSpan.FromSeconds(15),
                matchIndex: i);
            chunks.Add(frame.DishImageChunk);
        }
        Assert.Equal(new uint[] { 0, 1, 2 }, chunks.Select(c => c.Index));
        Assert.All(chunks, c => Assert.True(c.Data.Length <= 48 * 1024, "чанк не больше 48 KiB"));
        Assert.Equal(content, chunks.SelectMany(c => c.Data.ToByteArray()).ToArray());
        // request_id один на всю загрузку
        Assert.All(chunks, c => Assert.Equal(start.RequestId, c.RequestId));

        // Complete — после последнего чанка.
        var completeFrame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.DishImageUploadComplete, TimeSpan.FromSeconds(15));
        Assert.Equal(start.RequestId, completeFrame.DishImageUploadComplete.RequestId);

        // Шлюз отвечает результатом — отправитель завершается успехом.
        await ReplyResultAsync(gateway, start.RequestId, success: true);
        Assert.True(await upload);
    }

    [Fact]
    public async Task Upload_RejectedResult_ReturnsFalse()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        var job = new DishImageUploadJob(Guid.NewGuid(), "img.jpg", "image/jpeg", ImageBytes(1000));
        var upload = sut.UploadSender.UploadAsync(job, CancellationToken.None);

        var startFrame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.DishImageUploadStart, TimeSpan.FromSeconds(15));
        var completeFrame = await gateway.WaitReceivedAsync(
            f => f.BodyCase == Frame.BodyOneofCase.DishImageUploadComplete, TimeSpan.FromSeconds(15));

        await ReplyResultAsync(gateway, startFrame.DishImageUploadStart.RequestId,
            success: false, errorCode: "too_large", message: "totalSize must be between 1 and 10 bytes");
        Assert.False(await upload);
    }

    [Fact]
    public async Task Upload_UnsupportedContentType_SkipsWithoutFrames()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // gif шлюз не принимает (invalid_content_type) — не спамим, не отправляем ни кадра.
        var job = new DishImageUploadJob(Guid.NewGuid(), "img.gif", "image/gif", ImageBytes(1000));
        Assert.False(await sut.UploadSender.UploadAsync(job, CancellationToken.None));

        await Task.Delay(300);
        Assert.DoesNotContain(gateway.Received,
            f => f.BodyCase == Frame.BodyOneofCase.DishImageUploadStart);
    }

    [Fact]
    public async Task Upload_ImageKeyWithSlash_SkipsWithoutFrames()
    {
        var (gateway, sut) = await StartAsync();
        await using var sutOwner = sut;
        await using var gatewayOwner = gateway;

        // image_key с '/' — validate_image_key шлюза отверг бы; локально не отправляем вовсе.
        var job = new DishImageUploadJob(Guid.NewGuid(), "a/b.jpg", "image/jpeg", ImageBytes(1000));
        Assert.False(await sut.UploadSender.UploadAsync(job, CancellationToken.None));

        await Task.Delay(300);
        Assert.DoesNotContain(gateway.Received,
            f => f.BodyCase == Frame.BodyOneofCase.DishImageUploadStart);
    }
}
