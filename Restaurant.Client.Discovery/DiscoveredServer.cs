namespace Restaurant.Client.Discovery;

public record DiscoveredServer(
    string Name,
    string Host,
    int Port,
    string PointId,
    string BaseUrl);