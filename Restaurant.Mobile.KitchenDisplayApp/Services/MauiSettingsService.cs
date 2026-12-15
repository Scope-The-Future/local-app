using Restaurant.Client.Discovery;

namespace Restaurant.Mobile.KitchenDisplayApp.Services;

public class MauiSettingsService : IClientSettingsService
{
    private const string ServerUrlKey = "server_url";

    public string? GetSavedServerUrl()
    {
        return Preferences.Get(ServerUrlKey, null);
    }

    public void SaveServerUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        url = url.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "http://" + url;
        }
        if (!url.EndsWith("/")) url += "/";

        Preferences.Set(ServerUrlKey, url);
    }
}