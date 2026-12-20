using CommunityToolkit.Mvvm.ComponentModel;

namespace Restaurant.Mobile.HostApp.Models;

public sealed partial class HourlyBar : ObservableObject
{
    public int Hour { get; }
    public string HourLabel => $"{Hour:00}:00";
    [ObservableProperty] public partial int Count { get; set; }
    public Color Color { get; }

    public HourlyBar(int hour, int count, Color color)
    {
        Hour = hour;
        Count = count;
        Color = color;
    }
}