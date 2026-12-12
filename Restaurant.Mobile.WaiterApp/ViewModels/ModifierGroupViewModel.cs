using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Contracts.Menu.DTO;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class ModifierGroupViewModel : ObservableObject
{
    public Guid GroupId { get; }
    public string Name { get; }
    public int MinSelect { get; }
    public int MaxSelect { get; }   // 0 = без лимита
    public ObservableCollection<ModifierOptionViewModel> Options { get; }

    public string Constraints => MaxSelect switch
    {
        1 => MinSelect == 1 ? "обязательно выбрать" : "не более одного",
        0 => "сколько угодно",
        _ => MinSelect > 0 ? $"{MinSelect}–{MaxSelect}" : $"до {MaxSelect}",
    };

    public ModifierGroupViewModel(ModifierGroupDto dto)
    {
        GroupId = dto.ModifierGroupId;
        Name = dto.Name;
        MinSelect = dto.MinSelect;
        MaxSelect = dto.MaxSelect;
        Options = new ObservableCollection<ModifierOptionViewModel>(
            dto.Options.Select(o => new ModifierOptionViewModel(this, o.ModifierOptionId, o.Name, o.PriceDelta)));
    }


    internal void OnOptionSelected(ModifierOptionViewModel opt)
    {
        if (MaxSelect == 1)
        {
            foreach (var o in Options)
                if (!ReferenceEquals(o, opt) && o.IsSelected)
                    o.IsSelected = false;
        }
        else if (MaxSelect > 1)
        {
            int selected = Options.Count(o => o.IsSelected);
            if (selected > MaxSelect)
                opt.IsSelected = false;
        }
    }
}