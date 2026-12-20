using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Server.Sync;

public static class ProtoJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static Struct ToStruct(object? obj)
    {
        if (obj is null) return new Struct();
        var json = JsonSerializer.Serialize(obj, obj.GetType(), Options);
        return Struct.Parser.ParseJson(json);
    }

    public static T? FromStruct<T>(Struct? s) where T : class
    {
        if (s is null) return null;
        var json = JsonFormatter.Default.Format(s);
        return JsonSerializer.Deserialize<T>(json, Options);
    }

    /// <summary>Struct -> JSON-строка (для логов / сырой передачи).</summary>
    public static string ToJson(Struct? s) =>
        s is null ? "{}" : JsonFormatter.Default.Format(s);
}