using Restaurant.Mobile.WaiterApp.ViewModels;

namespace Restaurant.Mobile.WaiterApp.Views;

public partial class OrdersPage : ContentPage
{
	public OrdersPage(OrdersViewModel vm)
	{
		InitializeComponent();
		BindingContext = vm;
	}
}