using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Contracts.Menu.DTO;

namespace Restaurant.Mobile.ShefApp.Models;

public sealed partial class IngredientPick : ObservableObject
{
    public IngredientDto Source { get; }
    public Guid IngredientId => Source.IngredientId;
    public string Name => Source.Name;
    public string KindUnit => $"{Source.Kind} · {Source.Unit}";

    [ObservableProperty] public partial bool IsAdded { get; set; }

    public IngredientPick(IngredientDto source, bool isAdded = false)
    {
        Source = source;
        IsAdded = isAdded;
    }
}