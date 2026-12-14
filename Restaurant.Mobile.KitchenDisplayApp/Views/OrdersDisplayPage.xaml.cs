using Restaurant.Mobile.KitchenDisplayApp.ViewModels;

namespace Restaurant.Mobile.KitchenDisplayApp.Views;

public partial class OrdersDisplayPage : ContentPage
{
	public OrdersDisplayPage(OrdersDisplayViewModel vm)
	{
		InitializeComponent();
		BindingContext = vm;
	}
}