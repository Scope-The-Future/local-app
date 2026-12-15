using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Refit;
using Restaurant.Client.Discovery;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Contracts.Orders.Refit;
using Restaurant.Mobile.WaiterApp.Services;
using Restaurant.Mobile.WaiterApp.ViewModels;
using Restaurant.Mobile.WaiterApp.Views;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Mobile.WaiterApp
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
            //#region config files

            //var assembly = typeof(MauiProgram).Assembly;

            //using (var stream = assembly.GetManifestResourceStream("appsettings.json"))
            //{
            //    if (stream != null)
            //        builder.Configuration.AddJsonStream(stream);
            //}

//#if DEBUG
//            using (var stream = assembly.GetManifestResourceStream("appsettings.Development.json"))
//            {
//                if (stream != null)
//                    builder.Configuration.AddJsonStream(stream);
//            }
//#endif
//            #endregion

            builder.Services.AddSingleton<IClientSettingsService, MauiSettingsService>();
            builder.Services.AddSingleton<IServerDiscoveryService, ServerDiscoveryService>();


            //string apiBaseUrl = builder.Configuration.GetValue<string>("ApiSettings:BaseUrl")
            //                    ?? "https://api.your-production-domain.com/";
            var jsonOptions = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                Converters = { new JsonStringEnumConverter() }
            };
            var refitSettings = new RefitSettings(new SystemTextJsonContentSerializer(jsonOptions));

            builder.Services
                 .AddRefitClient<IMenuData>(refitSettings)
                 .ConfigureHttpClient((sp, client) =>
                 {
                     var discovery = sp.GetRequiredService<IServerDiscoveryService>();
                     client.BaseAddress = new Uri(discovery.GetBaseUrl());
                 })
                 .AddStandardResilienceHandler();

            builder.Services
                .AddRefitClient<IOrderApi>(refitSettings)
                .ConfigureHttpClient((sp, client) =>
                {
                    var discovery = sp.GetRequiredService<IServerDiscoveryService>();
                    client.BaseAddress = new Uri(discovery.GetBaseUrl());
                })
                .AddStandardResilienceHandler();

            builder.Services.AddSingleton<IOrderHubService>(sp =>
            {
                var discovery = sp.GetRequiredService<IServerDiscoveryService>();
                var baseUrl = discovery.GetBaseUrl();

                var cleanBaseUrl = baseUrl.TrimEnd('/');
                var hubUrl = $"{cleanBaseUrl}/hubs/orders";

                return new OrderHubService(hubUrl, sp.GetRequiredService<ILogger<OrderHubService>>());
            });


            builder.Services.AddSingleton<IOrderBoardService, OrderBoardService>();

            builder.Services.AddSingleton<ICartService, CartService>();
            builder.Services.AddSingleton<INavigationStore, NavigationStore>();
            builder.Services.AddSingleton<IDialogService, DialogService>();

            #region vm and pages
            builder.Services.AddTransient<MenuViewModel>();
            builder.Services.AddTransient<MenuPage>();
            builder.Services.AddTransient<DishDetailViewModel>();
            builder.Services.AddTransient<DishDetailPage>();
            builder.Services.AddTransient<CartViewModel>();
            builder.Services.AddTransient<CartPage>();
            builder.Services.AddTransient<ServeViewModel>();
            builder.Services.AddTransient<ServePage>();
            builder.Services.AddTransient<OrdersViewModel>();
            builder.Services.AddTransient<OrdersPage>();
            #endregion

#if DEBUG
            builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}
