using Restaurant.Mobile.HostApp.ViewModels;

namespace Restaurant.Mobile.HostApp.Views;

[QueryProperty(nameof(TableNumber), "tableNumber")]
public partial class ReservePage : ContentPage
{
    private string? _tableNumber;

    public string TableNumber
    {
        get => _tableNumber ?? string.Empty;
        set => _tableNumber = value;
    }

    public ReservePage(ReserveViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ReserveViewModel vm && !string.IsNullOrEmpty(_tableNumber))
            await vm.LoadAsync(_tableNumber);
    }
}