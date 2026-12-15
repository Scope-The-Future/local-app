using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Domain;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.WaiterApp.Models;

public sealed partial class WaiterOrderRow : ObservableObject
{
    public Guid OrderId { get; }
    public int OrderNumber { get; }
    public string TableDisplay { get; }
    public string SourceDisplay { get; }
    public ObservableCollection<WaiterItemRow> Items { get; } = new();

    [ObservableProperty] public partial bool IsExpanded { get; set; }

    public WaiterOrderRow(Guid orderId, int number, string table, string source)
    {
        OrderId = orderId;
        OrderNumber = number;
        TableDisplay = table;
        SourceDisplay = source;
    }

    public void AttachItem(WaiterItemRow item)
    {
        item.PropertyChanged += (_, _) => NotifySummary();
        Items.Add(item);
    }

    public bool HasCooking => Items.Any(i => i.Status is OrderItemStatus.Accepted or OrderItemStatus.InProgress);
    public int CookingCount => Items.Count(i => i.Status is OrderItemStatus.Accepted or OrderItemStatus.InProgress);
    public int ReadyCount => Items.Count(i => i.Status == OrderItemStatus.Ready);
    public int ActiveCount => Items.Count(i => i.Status is OrderItemStatus.Accepted or OrderItemStatus.InProgress or OrderItemStatus.Ready);

    public string SummaryText =>
        CookingCount > 0 || ReadyCount > 0
            ? $"{CookingCount} в работе · {ReadyCount} готово"
            : "нет активных позиций";

    private void NotifySummary()
    {
        OnPropertyChanged(nameof(HasCooking));
        OnPropertyChanged(nameof(CookingCount));
        OnPropertyChanged(nameof(ReadyCount));
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(SummaryText));
    }
}