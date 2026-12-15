using Microsoft.Extensions.DependencyInjection;
using Restaurant.Client.Discovery;

namespace Restaurant.Mobile.WaiterApp;

public partial class App : Application
{
    private readonly IServerDiscoveryService _discovery;
    public App(IServerDiscoveryService discovery)
    {
        InitializeComponent();
        _discovery = discovery;
    }


    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new ContentPage
        {
            Content = new ActivityIndicator
            {
                IsRunning = true,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            }
        });

        _ = InitializeAsync(window);
        return window;
    }

    private async Task InitializeAsync(Window window)
    {
        try
        {
            //#if ANDROID
            //            var wifi = (Android.Net.Wifi.WifiManager)Android.App.Application.Context
            //                .GetSystemService(Android.Content.Context.WifiService)!;
            //            using var mlock = wifi.CreateMulticastLock("mdns")!;
            //            mlock.Acquire();
            //#endif
            await _discovery.EnsureDiscoveredAsync();
            window.Page = new AppShell();
        }
        catch (Exception ex)
        {
            window.Page = CreateErrorPage(ex);
        }
    }

    private static ContentPage CreateErrorPage(Exception ex) => new()
    {
        Content = new VerticalStackLayout
        {
            Padding = 24,
            Spacing = 16,
            VerticalOptions = LayoutOptions.Center,
            Children =
        {
            new Label
            {
                Text = "Не удалось подключиться к серверу точки.",
                FontSize = 18,
                FontAttributes = FontAttributes.Bold,
                HorizontalTextAlignment = TextAlignment.Center
            },
            new Label
            {
                Text = $"Ошибка: {ex.Message}\n\nУбедитесь, что:\n1. Сервер точки запущен.\n2. Устройство подключено к той же Wi-Fi сети.",
                TextColor = Colors.Gray,
                HorizontalTextAlignment = TextAlignment.Center
            }
        }
        }
    };
}