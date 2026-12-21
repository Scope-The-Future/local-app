using CommunityToolkit.Mvvm.ComponentModel;

namespace Restaurant.Mobile.ShefApp.Models;

public sealed partial class DraftRecipeLine : ObservableObject
{
    public Guid IngredientId { get; }
    public string IngredientName { get; }
    public string Unit { get; }

    [ObservableProperty] public partial decimal GrossText { get; set; }
    [ObservableProperty] public partial decimal NetText { get; set; }

    public DraftRecipeLine(Guid ingredientId, string ingredientName, string unit, decimal gross = 0, decimal net = 0)
    {
        IngredientId = ingredientId;
        IngredientName = ingredientName;
        Unit = unit;
        GrossText = gross;
        NetText = net;
    }
}