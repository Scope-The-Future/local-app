using Restaurant.Mobile.WaiterApp.ViewModels;

namespace Restaurant.Mobile.WaiterApp.Views;

public partial class DishDetailPage : ContentPage
{
	public DishDetailPage(DishDetailViewModel vm)
	{
		InitializeComponent();
		BindingContext = vm;
	}
}