using Microsoft.Extensions.Logging;
using Refit;
using Restaurant.Client.Discovery;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Mobile.ShefApp.Services;
using Restaurant.Mobile.ShefApp.ViewModels;
using Restaurant.Mobile.ShefApp.Views;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Restaurant.Mobile.ShefApp
{
    public static class MauiProgram
    {
        public static void AddRefit<T>(this MauiAppBuilder builder, RefitSettings refitSettings) where T : class
        {
            builder.Services
                .AddRefitClient<T>(refitSettings)
                .ConfigureHttpClient((sp, client) =>
                {
                    var discovery = sp.GetRequiredService<IServerDiscoveryService>();
                    client.BaseAddress = new Uri(discovery.GetBaseUrl());
                })
                .AddStandardResilienceHandler();
        }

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

            builder.AddRefit<IStopListApi>(refitSettings);
            builder.AddRefit<IChefMenuApi>(refitSettings);
            builder.AddRefit<IIngredientApi>(refitSettings);
            builder.AddRefit<IModifierGroupApi>(refitSettings);


            builder.Services.AddSingleton<IStopListService, StopListService>();
            builder.Services.AddSingleton<IDishEditorService, DishEditorService>();
            builder.Services.AddSingleton<IDialogService, DialogService>();

            builder.Services.AddTransient<StopListViewModel>();
            builder.Services.AddTransient<StopListPage>();
            builder.Services.AddTransient<AddDishViewModel>();
            builder.Services.AddTransient<AddDishPage>();
            builder.Services.AddTransient<RecipeViewModel>();
            builder.Services.AddTransient<RecipePage>();
            builder.Services.AddTransient<AddIngredientViewModel>();
            builder.Services.AddTransient<AddIngredientPage>();
            builder.Services.AddTransient<ModifierGroupsViewModel>();
            builder.Services.AddTransient<ModifierGroupsPage>();
            builder.Services.AddTransient<AddModifierGroupViewModel>();
            builder.Services.AddTransient<AddModifierGroupPage>();
#if DEBUG
            builder.Logging.AddDebug();
#endif

            return builder.Build();
        }
    }
}
