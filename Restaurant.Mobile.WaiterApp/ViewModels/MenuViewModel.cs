using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Domain;
using Restaurant.Mobile.WaiterApp.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;

namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class MenuViewModel : ObservableObject
{
    private readonly IMenuData _menuData;
    private readonly ICartService _cart;
    private readonly INavigationStore _navStore;

    private readonly List<MenuItemViewModel> _allItems = new();

    private MenuItemType? _selectedItemType;
    private string? _selectedCategory;
    private Station? _selectedStation;

    public ObservableCollection<MenuItemViewModel> Items { get; } = new();
    private bool _suppressFilter;
    public ObservableCollection<FilterChipViewModel> ItemTypeChips { get; } = new();
    public ObservableCollection<FilterChipViewModel> CategoryChips { get; } = new();
    public ObservableCollection<FilterChipViewModel> StationChips { get; } = new();

    // Ваш правильный и рабочий вариант по документации:
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial string MenuName { get; set; } = string.Empty;
    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool OnlyAvailable { get; set; }


    public MenuViewModel(IMenuData menuData, ICartService cart, INavigationStore navStore)
    {
        _menuData = menuData;
        _cart = cart;
        _navStore = navStore;

        BuildItemTypeChips();
        BuildStationChips();
        CategoryChips.Add(new FilterChipViewModel("Все", "category", null, OnChipTapped) { IsSelected = true });
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_suppressFilter) ApplyFilter();
    }

    partial void OnOnlyAvailableChanged(bool value)
    {
        if (!_suppressFilter) ApplyFilter();
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken ct)
    {
        if (_allItems.Count > 0)
            return;

        IsLoading = true;
        HasError = false;
        ErrorMessage = string.Empty;

        try
        {
            Debug.WriteLine($"[Menu] requesting menu ...");

            var menuResp = await _menuData.GetMenuAsync(ct);
            Debug.WriteLine($"[Menu] /api/menu -> {menuResp.StatusCode}");

            if (!menuResp.IsSuccessStatusCode || menuResp.Content is null)
            {
                HasError = true;
                ErrorMessage = menuResp.Error?.Message ?? "Меню недоступно";
                Debug.WriteLine($"[Menu] menu request failed: {menuResp.Error?.ToString()}");
                return;
            }

            Dictionary<Guid, DishAvailabilityDto>? availability = null;
            try
            {
                var availResp = await _menuData.GetAvailabilityAsync(ct);
                Debug.WriteLine($"[Menu] /api/menu/availability -> {availResp.StatusCode}");
                if (availResp.IsSuccessStatusCode && availResp.Content is not null)
                    availability = availResp.Content.ToDictionary(a => a.DishId);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Menu] availability failed (fallback to catalog): {ex}");
            }

            MenuName = menuResp.Content.Name;
            var allGroups = menuResp.Content.ModifierGroups;

            _allItems.Clear();
            foreach (var dish in menuResp.Content.Dishes)
            {
                var avail = availability?.GetValueOrDefault(dish.DishId);
                var isAvailable = avail?.IsAvailable ?? true;
                var localPrice = avail?.LocalPrice;

                var groups = allGroups
                    .Where(g => dish.ModifierGroupIds.Contains(g.ModifierGroupId))
                    .ToList();

                _allItems.Add(new MenuItemViewModel(dish, groups, localPrice, isAvailable, _cart, _navStore));
            }

            BuildCategoryChips();
            ApplyFilter();
            Debug.WriteLine($"[Menu] loaded {_allItems.Count} dishes");
        }
        catch (OperationCanceledException)
        {
            Debug.WriteLine("[Menu] load cancelled");
        }
        catch (Exception ex)
        {
            HasError = true;
            ErrorMessage = "Не удалось загрузить меню. Проверьте соединение с сервером точки.";
            Debug.WriteLine($"[Menu] load FAILED: {ex}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    #region Фильтры-чипы

    private void BuildItemTypeChips()
    {
        ItemTypeChips.Add(new FilterChipViewModel("Все", "itemType", null, OnChipTapped) { IsSelected = true });
        ItemTypeChips.Add(new FilterChipViewModel("Еда", "itemType", nameof(MenuItemType.Dish), OnChipTapped));
        ItemTypeChips.Add(new FilterChipViewModel("Напитки", "itemType", nameof(MenuItemType.Beverage), OnChipTapped));
        ItemTypeChips.Add(new FilterChipViewModel("Алкоголь", "itemType", nameof(MenuItemType.Alcohol), OnChipTapped));
    }

    private void BuildStationChips()
    {
        StationChips.Add(new FilterChipViewModel("Все", "station", null, OnChipTapped) { IsSelected = true });
        StationChips.Add(new FilterChipViewModel("Кухня", "station", nameof(Station.Kitchen), OnChipTapped));
        StationChips.Add(new FilterChipViewModel("Бар", "station", nameof(Station.Bar), OnChipTapped));
        StationChips.Add(new FilterChipViewModel("Кондитерский", "station", nameof(Station.Pastry), OnChipTapped));
    }

    private void BuildCategoryChips()
    {
        var cats = _allItems
            .Select(i => i.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c)
            .ToList();

        if (_selectedCategory is not null && !cats.Contains(_selectedCategory, StringComparer.OrdinalIgnoreCase))
            _selectedCategory = null;

        CategoryChips.Clear();
        CategoryChips.Add(new FilterChipViewModel("Все", "category", null, OnChipTapped));
        foreach (var cat in cats)
        {
            CategoryChips.Add(new FilterChipViewModel(cat, "category", cat, OnChipTapped));
        }

        foreach (var c in CategoryChips)
        {
            c.IsSelected = string.Equals(c.Value, _selectedCategory, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void OnChipTapped(FilterChipViewModel chip)
    {
        var chips = chip.Group switch
        {
            "itemType" => ItemTypeChips,
            "category" => CategoryChips,
            "station" => StationChips,
            _ => null
        };
        if (chips is null) return;

        bool turningOff = chip.IsSelected && chip.Value is not null;
        string? activeValue = turningOff ? null : chip.Value;

        foreach (var c in chips)
        {
            c.IsSelected = c.Value == activeValue;
        }

        ApplyGroupSelection(chip.Group, activeValue);
        ApplyFilter();
    }

    private void ApplyGroupSelection(string group, string? value)
    {
        switch (group)
        {
            case "itemType":
                _selectedItemType = value is null ? null : Enum.Parse<MenuItemType>(value);
                break;
            case "category":
                _selectedCategory = value;
                break;
            case "station":
                _selectedStation = value is null ? null : Enum.Parse<Station>(value);
                break;
        }
    }

    #endregion

    /// <summary>
    /// Упрощенная и надежная фильтрация для MAUI CollectionView.
    /// </summary>
    private void ApplyFilter()
    {
        var query = SearchText?.Trim() ?? string.Empty;

        var filteredItems = _allItems.Where(m =>
            (string.IsNullOrWhiteSpace(query) || m.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
            (!_selectedItemType.HasValue || m.ItemType == _selectedItemType.Value) &&
            (_selectedStation is null || m.Station == _selectedStation) &&
            (string.IsNullOrWhiteSpace(_selectedCategory) || string.Equals(m.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase)) &&
            (!OnlyAvailable || m.IsAvailable)
        ).ToList();

        Items.Clear();
        foreach (var item in filteredItems)
        {
            Items.Add(item);
        }

    }

    [RelayCommand]
    private void ResetFilters()
    {
        _suppressFilter = true;
        try
        {
            SearchText = string.Empty;
            OnlyAvailable = false;
            _selectedItemType = null;
            _selectedCategory = null;
            _selectedStation = null;

            ResetChips(ItemTypeChips);
            ResetChips(StationChips);
            ResetChips(CategoryChips);

            ApplyFilter();

            Debug.WriteLine("[Menu] Фильтры сброшены");
        }
        finally
        {
            _suppressFilter = false;
        }
    }

    private void ResetChips(ObservableCollection<FilterChipViewModel> chips)
    {
        foreach (var chip in chips)
            chip.IsSelected = chip.Value is null;
        
    }
}