using Restaurant.Mobile.WaiterApp.ViewModels;

namespace Restaurant.Mobile.WaiterApp.Views;

public partial class ServePage : ContentPage
{
	public ServePage(ServeViewModel vm)
	{
		InitializeComponent();
		BindingContext = vm;
	}
}