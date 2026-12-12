using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Domain;
using Restaurant.Mobile.WaiterApp.Models;
using Restaurant.Mobile.WaiterApp.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed record InfoRow(string Label, string Value);

public sealed record CourseOption(string Label, int? Value);

public sealed partial class DishDetailViewModel : ObservableObject
{
    private readonly INavigationStore _navStore;
    private readonly ICartService _cart;
    private DishSelection? _sel;

    [ObservableProperty] public partial bool HasData { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = string.Empty;
    [ObservableProperty] public partial string StopListNote { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsNotAvailable { get; set; }

    public ObservableCollection<InfoRow> InfoRows { get; } = new();
    public ObservableCollection<RemovableComponentViewModel> RemovableComponents { get; } = new();
    public ObservableCollection<ModifierGroupViewModel> ModifierGroups { get; } = new();

    // Курс подачи: null = «подать сразу» (OrderItem.Course).
    public List<CourseOption> CourseOptions { get; } = new()
    {
        new("Подать сразу", null),
        new("Курс 1", 1),
        new("Курс 2", 2),
        new("Курс 3", 3),
        new("Курс 4", 4),
        new("Курс 5", 5),
    };

    [ObservableProperty] public partial CourseOption? SelectedCourseOption { get; set; }
    [ObservableProperty] public partial int Qty { get; set; } = 1;
    [ObservableProperty] public partial string SeatText { get; set; } = string.Empty;
    [ObservableProperty] public partial string Notes { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    public partial string ValidationError { get; set; } = string.Empty;
    public bool HasValidationError => !string.IsNullOrEmpty(ValidationError);

    public bool HasRemovable => RemovableComponents.Count > 0;
    public bool HasModifiers => ModifierGroups.Count > 0;

    public DishDetailViewModel(INavigationStore navStore, ICartService cart)
    {
        _navStore = navStore;
        _cart = cart;
        SelectedCourseOption = CourseOptions[0];
        LoadFromStore();
    }

    private void LoadFromStore()
    {
        _sel = _navStore.SelectedDish;
        if (_sel is null)
        {
            HasData = false;
            Title = "Блюдо не выбрано";
            AddToCartCommand.NotifyCanExecuteChanged();
            return;
        }

        var dish = _sel.Dish;
        HasData = true;
        Title = dish.Name;
        IsNotAvailable = !_sel.IsAvailable;
        StopListNote = _sel.IsAvailable ? string.Empty : "Блюдо в стоп-листе — добавить нельзя";

        BuildInfoRows(dish, _sel.DisplayPrice);
        BuildRemovableComponents(dish);
        BuildModifierGroups(_sel.ModifierGroups);
        OnPropertyChanged(nameof(HasRemovable));
        OnPropertyChanged(nameof(HasModifiers));

        AddToCartCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Скомпоновать инфо-карточку из всех полей DTO (только осмысленные строки)</summary>
    private void BuildInfoRows(DishFullDto dish, decimal displayPrice)
    {
        InfoRows.Clear();

        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                InfoRows.Add(new InfoRow(label, value));
        }

        // Цена точки vs каталог (если переопределена — показать обе).
        Add("Цена", displayPrice != dish.BasePrice
            ? $"{displayPrice:0.##} ₽  (каталог: {dish.BasePrice:0.##} ₽)"
            : $"{displayPrice:0.##} ₽");

        Add("Категория", dish.Category);
        Add("Цех", StationLabel(dish.Station));
        Add("Время готовки", dish.CookTimeMin is { } m ? $"{m} мин" : null);
        Add("Алкоголь", dish.AbvPercent is { } abv ? $"{abv:0.#}% об" : null);
        Add("Возраст", dish.AgeRestriction >= 18 ? "18+" : null);
        Add("Аллергены", dish.Allergens.Count > 0 ? string.Join(", ", dish.Allergens) : null);
        Add("Может содержать", dish.MayContain.Count > 0 ? string.Join(", ", dish.MayContain) : null);
        Add("Добавки", dish.Additives.Count > 0 ? string.Join(", ", dish.Additives) : null);
        Add("Теги", dish.Tags.Count > 0 ? string.Join(", ", dish.Tags) : null);
        Add("Состав ГМО", dish.ContainsGmo ? "содержит" : null);
        Add("Детское меню", dish.IsChildrenMenu ? "да" : null);
        Add("Доставка", dish.CanDeliver ? "доступна" : null);
    }

    private void BuildRemovableComponents(DishFullDto dish)
    {
        RemovableComponents.Clear();
    }

    private void BuildModifierGroups(IReadOnlyList<ModifierGroupDto>? groups)
    {
        ModifierGroups.Clear();
        if (groups is null) return;
        foreach (var g in groups)
            ModifierGroups.Add(new ModifierGroupViewModel(g));
    }

    private static string StationLabel(Station s) => s switch
    {
        Station.Kitchen => "Кухня",
        Station.Bar => "Бар",
        Station.Pastry => "Кондитерский",
        _ => s.ToString(),
    };

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddToCartAsync()
    {
        if (_sel is null) return;

        foreach (var g in ModifierGroups)
        {
            int selected = g.Options.Count(o => o.IsSelected);
            if (selected < g.MinSelect)
            {
                ValidationError = g.MinSelect == 1
                    ? $"«{g.Name}»: нужно выбрать вариант."
                    : $"«{g.Name}»: нужно выбрать минимум {g.MinSelect}.";
                return;
            }
        }
        ValidationError = string.Empty;

        short? seat = short.TryParse(SeatText, out var sv) ? sv : null;
        string? notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim();

        _cart.Add(_sel.Dish.DishId, _sel.Dish.Station, _sel.DisplayPrice, Qty, SelectedCourseOption?.Value, seat, notes, _sel.Dish.Name);

        await Shell.Current.GoToAsync("..");
    }

    private bool CanAdd() => _sel is not null && _sel.IsAvailable;

    [RelayCommand]
    private void IncreaseQty()
    {
        if (Qty < 99) Qty++;
    }

    [RelayCommand]
    private void DecreaseQty()
    {
        if (Qty > 1) Qty--;
    }
}