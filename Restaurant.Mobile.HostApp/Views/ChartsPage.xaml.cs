using Restaurant.Mobile.HostApp.ViewModels;

namespace Restaurant.Mobile.HostApp.Views;

public partial class ChartsPage : ContentPage
{
    public ChartsPage(ChartsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;

        DonutView.Drawable = viewModel.DonutDrawable;
        BarsView.Drawable = viewModel.BarsDrawable;

        viewModel.DonutChanged += () => DonutView.Invalidate();
        viewModel.BarsChanged += () => BarsView.Invalidate();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is ChartsViewModel vm)
            await vm.RefreshCommand.ExecuteAsync(null);
    }
}