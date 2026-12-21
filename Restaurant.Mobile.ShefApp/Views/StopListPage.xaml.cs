using Restaurant.Mobile.ShefApp.ViewModels;

namespace Restaurant.Mobile.ShefApp.Views;

public partial class StopListPage : ContentPage
{
    public StopListPage(StopListViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    /// <summary>При появлении — освежить список (на случай действий из других вкладок).</summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is StopListViewModel vm)
            await vm.RefreshCommand.ExecuteAsync(null);
    }
}