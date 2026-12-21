using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Contracts.Menu.DTO;

namespace Restaurant.Mobile.ShefApp.Models;

public sealed partial class ModifierGroupPick : ObservableObject
{
    public ModifierGroupDto Source { get; }
    public Guid ModifierGroupId => Source.ModifierGroupId;
    public string Name => Source.Name;
    public string Range => $"мин {Source.MinSelect} · макс {Source.MaxSelect}";

    /// <summary>Список опций одной строкой для подсказки под названием группы.</summary>
    public string OptionsSummary => Source.Options.Count == 0
        ? "без опций"
        : string.Join(", ", Source.Options.Select(o => o.Name));

    [ObservableProperty] public partial bool IsSelected { get; set; }

    public ModifierGroupPick(ModifierGroupDto source, bool isSelected = false)
    {
        Source = source;
        IsSelected = isSelected;
    }
}