using CommunityToolkit.Mvvm.ComponentModel;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class RemovableComponentViewModel : ObservableObject
{
    public string Name { get; }

    [ObservableProperty] public partial bool IsRemoved { get; set; }

    public RemovableComponentViewModel(string name)
    {
        Name = name;
    }
}