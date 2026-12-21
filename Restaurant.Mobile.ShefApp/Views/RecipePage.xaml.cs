using Restaurant.Mobile.ShefApp.ViewModels;

namespace Restaurant.Mobile.ShefApp.Views;

public partial class RecipePage : ContentPage
{
    public RecipePage(RecipeViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    /// <summary>При появлении — освежить галочки (ингредиенты могли добавиться/удалиться).</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is RecipeViewModel vm)
            vm.OnPageAppearing();
    }
}