using Restaurant.Mobile.WaiterApp.Views;

namespace Restaurant.Mobile.WaiterApp
{
    public partial class AppShell : Shell
    {
        public AppShell()
        {
            InitializeComponent();
            Routing.RegisterRoute("dishdetail", typeof(DishDetailPage));
        }
    }
}
