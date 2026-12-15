using System.Text.Json.Serialization;

namespace Restaurant.Contracts.Point.DTO;

public sealed class UpdatePointRequest
{
    [JsonPropertyName("code")] public string? Code { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("timezone")] public string? Timezone { get; set; }
    [JsonPropertyName("is_active")] public bool? IsActive { get; set; }
    [JsonPropertyName("gateway_ws_url")] public string? GatewayWsUrl { get; set; }
    [JsonPropertyName("fleet_sync_base_url")] public string? FleetSyncBaseUrl { get; set; }
    [JsonPropertyName("point_token")] public string? PointToken { get; set; }
    [JsonPropertyName("push_token")] public string? PushToken { get; set; }
}