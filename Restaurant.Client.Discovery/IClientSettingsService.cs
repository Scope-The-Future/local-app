namespace Restaurant.Client.Discovery;

public interface IClientSettingsService
{
    string? GetSavedServerUrl();
    void SaveServerUrl(string url);
}
