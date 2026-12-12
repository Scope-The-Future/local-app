using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class FilterChipViewModel : ObservableObject
{
    private readonly Action<FilterChipViewModel> _onSelect;

    public string Label { get; }
    public string Group { get; }
    public string? Value { get; }

    [ObservableProperty] public partial bool IsSelected { get; set; }

    public FilterChipViewModel(string label, string group, string? value, Action<FilterChipViewModel> onSelect)
    {
        Label = label;
        Group = group;
        Value = value;
        _onSelect = onSelect;
    }

    [RelayCommand]
    private void Select() => _onSelect(this);
}