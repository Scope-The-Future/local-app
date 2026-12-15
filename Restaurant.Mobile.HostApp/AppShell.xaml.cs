using Restaurant.Mobile.HostApp.Views;

namespace Restaurant.Mobile.HostApp
{
    public partial class AppShell : Shell
    {
        public AppShell()
        {
            InitializeComponent();
            Routing.RegisterRoute("tabledetail", typeof(TablesDetailPage));
            Routing.RegisterRoute("reserve", typeof(ReservePage));
        }
    }
}
