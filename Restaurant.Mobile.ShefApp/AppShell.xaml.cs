using Restaurant.Mobile.ShefApp.Views;

namespace Restaurant.Mobile.ShefApp
{
    public partial class AppShell : Shell
    {
        public AppShell()
        {
            InitializeComponent();

            Routing.RegisterRoute("recipe", typeof(RecipePage));
            Routing.RegisterRoute("addingredient", typeof(AddIngredientPage));
            Routing.RegisterRoute("modifiergroups", typeof(ModifierGroupsPage));
            Routing.RegisterRoute("addmodifiergroup", typeof(AddModifierGroupPage));
        }
    }
}
