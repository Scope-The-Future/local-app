using Microsoft.Extensions.Logging;
using Refit;
using Restaurant.Client.Discovery;
using Restaurant.Contracts.Bookings.Refit;
using Restaurant.Mobile.HostApp.Services;
using Restaurant.Mobile.HostApp.ViewModels;
using Restaurant.Mobile.HostApp.Views;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Mobile.HostApp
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
                .AddRefitClient<IBookingApi>(refitSettings)
                .ConfigureHttpClient((sp, client) =>
                {
                    var discovery = sp.GetRequiredService<IServerDiscoveryService>();
                    client.BaseAddress = new Uri(discovery.GetBaseUrl());
                })
                .AddStandardResilienceHandler();

            builder.Services.AddSingleton<IBookingHubService>(sp =>
            {
                var discovery = sp.GetRequiredService<IServerDiscoveryService>();
                var baseUrl = discovery.GetBaseUrl();

                var cleanBaseUrl = baseUrl.TrimEnd('/');
                var hubUrl = $"{cleanBaseUrl}/hubs/tables";

                return new BookingHubService(hubUrl, sp.GetRequiredService<ILogger<BookingHubService>>());
            });

            builder.Services.AddSingleton<IBookingService, BookingService>();

            builder.Services.AddTransient<TablesViewModel>();
            builder.Services.AddTransient<TablesPage>();
            builder.Services.AddTransient<TableDetailViewModel>();
            builder.Services.AddTransient<TablesDetailPage>();
            builder.Services.AddTransient<ReserveViewModel>();
            builder.Services.AddTransient<ReservePage>();
            builder.Services.AddTransient<ChartsViewModel>();
            builder.Services.AddTransient<ChartsPage>();

#if DEBUG
            builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}
