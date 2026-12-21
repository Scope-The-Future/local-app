using Restaurant.Mobile.ShefApp.ViewModels;

namespace Restaurant.Mobile.ShefApp.Views;

public partial class AddIngredientPage : ContentPage
{
    public AddIngredientPage(AddIngredientViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

}