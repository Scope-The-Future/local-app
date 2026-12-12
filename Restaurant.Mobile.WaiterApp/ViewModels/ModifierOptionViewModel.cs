using CommunityToolkit.Mvvm.ComponentModel;
namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class ModifierOptionViewModel : ObservableObject
{
    private readonly ModifierGroupViewModel _group;

    public Guid OptionId { get; }
    public string Name { get; }
    public decimal PriceDelta { get; }

    [ObservableProperty] public partial bool IsSelected { get; set; }

    public ModifierOptionViewModel(ModifierGroupViewModel group, Guid optionId, string name, decimal priceDelta)
    {
        _group = group;
        OptionId = optionId;
        Name = name;
        PriceDelta = priceDelta;
    }

    public string PriceDeltaDisplay => PriceDelta > 0 ? $"+{PriceDelta:0.##} ₽" : string.Empty;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value)
            _group.OnOptionSelected(this);
    }
}