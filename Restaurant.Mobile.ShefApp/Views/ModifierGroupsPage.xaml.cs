using Restaurant.Mobile.ShefApp.ViewModels;

namespace Restaurant.Mobile.ShefApp.Views;

public partial class ModifierGroupsPage : ContentPage
{
    public ModifierGroupsPage(ModifierGroupsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ModifierGroupsViewModel vm)
            vm.OnPageAppearing();
    }
}