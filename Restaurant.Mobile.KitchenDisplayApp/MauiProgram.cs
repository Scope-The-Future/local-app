using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Refit;
using Restaurant.Client.Discovery;
using Restaurant.Contracts.Orders.Refit;
using Restaurant.Mobile.KitchenDisplayApp.Services;
using Restaurant.Mobile.KitchenDisplayApp.ViewModels;
using Restaurant.Mobile.KitchenDisplayApp.Views;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Mobile.KitchenDisplayApp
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

            //            #region config (EmbeddedResource appsettings.json — как в WaiterApp)
            //            var assembly = typeof(MauiProgram).Assembly;
            //            using (var stream = assembly.GetManifestResourceStream("appsettings.json"))
            //            {
            //                if (stream != null)
            //                    builder.Configuration.AddJsonStream(stream);
            //            }
            //#if DEBUG
            //            using (var stream = assembly.GetManifestResourceStream("appsettings.Development.json"))
            //            {
            //                if (stream != null)
            //                    builder.Configuration.AddJsonStream(stream);
            //            }
            //#endif
            //            #endregion

            //            string apiBaseUrl = builder.Configuration.GetValue<string>("ApiSettings:BaseUrl")
            //                                ?? "http://localhost:5000/";
            //            string hubPath = "/hubs/orders";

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

            builder.Services.AddSingleton<IKitchenHubService>(sp =>
            {
                var discovery = sp.GetRequiredService<IServerDiscoveryService>();
                var baseUrl = discovery.GetBaseUrl();

                var cleanBaseUrl = baseUrl.TrimEnd('/');
                var hubUrl = $"{cleanBaseUrl}/hubs/orders";

                return new KitchenHubService(hubUrl, sp.GetRequiredService<ILogger<KitchenHubService>>());
            });

            builder.Services.AddSingleton<IOrdersStore, ApiOrdersStore>();
            builder.Services.AddSingleton<OrdersDisplayViewModel>();
            builder.Services.AddSingleton<OrdersDisplayPage>();

#if DEBUG
            builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}
