using CommunityToolkit.Mvvm.ComponentModel;

namespace Restaurant.Mobile.HostApp.Models;

public sealed partial class OccupancySegment : ObservableObject
{
    public string Label { get; }
    public Color Color { get; }
    [ObservableProperty] public partial int Count { get; set; }
    public string Display => $"{Label}: {Count}";

    public OccupancySegment(string label, Color color, int count)
    {
        Label = label;
        Color = color;
        Count = count;
    }
}