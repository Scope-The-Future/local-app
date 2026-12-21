using Restaurant.Mobile.ShefApp.ViewModels;

namespace Restaurant.Mobile.ShefApp.Views;

public partial class AddDishPage : ContentPage
{
    public AddDishPage(AddDishViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    /// <summary>При появлении — освежить сводки (техкарта/модификаторы могли измениться на вложенных страницах).</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is AddDishViewModel vm)
            vm.OnPageAppearing();
    }
}