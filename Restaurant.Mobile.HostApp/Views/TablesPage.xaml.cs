using Restaurant.Mobile.HostApp.ViewModels;

namespace Restaurant.Mobile.HostApp.Views;

public partial class TablesPage : ContentPage
{
    public TablesPage(TablesViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is TablesViewModel vm)
            await vm.RefreshCommand.ExecuteAsync(null);
    }
}