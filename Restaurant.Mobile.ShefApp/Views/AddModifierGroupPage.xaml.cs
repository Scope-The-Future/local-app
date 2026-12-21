using Restaurant.Mobile.ShefApp.ViewModels;

namespace Restaurant.Mobile.ShefApp.Views;

public partial class AddModifierGroupPage : ContentPage
{
	public AddModifierGroupPage(AddModifierGroupViewModel viewModel)
	{
		InitializeComponent();
        BindingContext = viewModel;
    }
}