using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Contracts.Menu.DTO;
using Restaurant.Contracts.Menu.Refit;
using Restaurant.Mobile.WaiterApp.Services;
using System.Collections.ObjectModel;


namespace Restaurant.Mobile.WaiterApp.ViewModels;

public sealed partial class MenuViewModel : ObservableObject
{
    private readonly IMenuData _menuData;
    private readonly ICartService _cart;

    private readonly List<MenuItemViewModel> _allItems = new();
    public ObservableCollection<MenuItemViewModel> Items { get; } = new();

    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial bool HasError { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; }
    [ObservableProperty] public partial string MenuName { get; set; }

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;
    public MenuViewModel(IMenuData menuData, ICartService cart)
    {
        _menuData = menuData;
        _cart = cart;
        ErrorMessage = string.Empty;
        MenuName = string.Empty;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();


    private void ApplyFilter()
    {
        var query = SearchText?.Trim() ?? string.Empty;

        var filteredItems = string.IsNullOrWhiteSpace(query)
            ? _allItems
            : _allItems.Where(m => m.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        Items.Clear();
        foreach (var item in filteredItems)
            Items.Add(item);
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken ct)
    {
        // Уже загружено — не дёргаем сервер повторно при возврате на экран
        if (Items.Count > 0)
            return;

        IsLoading = true;
        HasError = false;
        ErrorMessage = string.Empty;

        try
        {
            // Меню — обязательно: каталог (название, описание, базовая цена)
            var menuResp = await _menuData.GetMenuAsync(ct);
            if (!menuResp.IsSuccessStatusCode || menuResp.Content is null)
            {
                HasError = true;
                ErrorMessage = menuResp.Error?.Message ?? "Меню недоступно";
                return;
            }

            // Доступность на точке (стоп-лист + локальная цена) — опциональна:
            // если не пришла, показываем каталог с базовой ценой, считая всё доступным
            Dictionary<Guid, DishAvailabilityDto>? availability = null;
            try
            {
                var availResp = await _menuData.GetAvailabilityAsync(ct);
                if (availResp.IsSuccessStatusCode && availResp.Content is not null)
                    availability = availResp.Content.ToDictionary(a => a.DishId);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
            }

            MenuName = menuResp.Content.Name;
            _allItems.Clear();
            foreach (var dish in menuResp.Content.Dishes)
            {
                var avail = availability?.GetValueOrDefault(dish.DishId);
                var isAvailable = avail?.IsAvailable ?? true;
                var localPrice = avail?.LocalPrice;
                _allItems.Add(new MenuItemViewModel(dish, localPrice, isAvailable, _cart));
            }

            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            HasError = true;
            ErrorMessage = "Не удалось загрузить меню. Проверьте соединение с сервером точки.";
        }
        finally
        {
            IsLoading = false;
        }
    }
}