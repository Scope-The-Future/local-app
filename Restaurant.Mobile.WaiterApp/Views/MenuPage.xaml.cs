using Restaurant.Mobile.WaiterApp.ViewModels;

namespace Restaurant.Mobile.WaiterApp.Views;

public partial class MenuPage : ContentPage
{
    public MenuPage(MenuViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (BindingContext is MenuViewModel vm)
            await vm.LoadCommand.ExecuteAsync(null);
    }
}