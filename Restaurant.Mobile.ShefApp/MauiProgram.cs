using Microsoft.Extensions.Logging;
using Refit;
using Restaurant.Client.Discovery;
using Restaurant.Contracts.Orders.Refit;
using Restaurant.Mobile.ShefApp.Services;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Mobile.ShefApp
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });
            builder.Services.AddSingleton<IClientSettingsService, MauiSettingsService>();
            builder.Services.AddSingleton<IServerDiscoveryService, ServerDiscoveryService>();

            var jsonOptions = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                Converters = { new JsonStringEnumConverter() }
            };
            var refitSettings = new RefitSettings(new SystemTextJsonContentSerializer(jsonOptions));

            builder.Services
                .AddRefitClient<IOrderApi>(refitSettings)
                .ConfigureHttpClient((sp, client) =>
                {
                    var discovery = sp.GetRequiredService<IServerDiscoveryService>();
                    client.BaseAddress = new Uri(discovery.GetBaseUrl());
                })
                .AddStandardResilienceHandler();
#if DEBUG
            builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}
