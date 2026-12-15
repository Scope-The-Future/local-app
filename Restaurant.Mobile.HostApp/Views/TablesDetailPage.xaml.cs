using Restaurant.Mobile.HostApp.ViewModels;

namespace Restaurant.Mobile.HostApp.Views;

[QueryProperty(nameof(TableNumber), "tableNumber")]
public partial class TablesDetailPage : ContentPage
{
    private string? _tableNumber;

    public string TableNumber
    {
        get => _tableNumber ?? string.Empty;
        set => _tableNumber = value;
    }

    public TablesDetailPage(TableDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is TableDetailViewModel vm && !string.IsNullOrEmpty(_tableNumber))
            await vm.LoadAsync(_tableNumber);
    }
}