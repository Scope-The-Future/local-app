using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Domain;
using Restaurant.Mobile.KitchenDisplayApp.Models;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.KitchenDisplayApp.ViewModels;

/// <summary>
/// Дорожка доски = один статус (Accepted/InProgress/Ready/Served) + колонка карточек.
/// <see cref="Count"/> авто-обновляется при изменении <see cref="Tickets"/>.
/// </summary>
public sealed partial class LaneViewModel : ObservableObject
{
    public string Title { get; }
    public Color Accent { get; }
    public OrderItemStatus Status { get; }
    public ObservableCollection<KitchenTicket> Tickets { get; } = new();

    [ObservableProperty] public partial int Count { get; set; }

    public LaneViewModel(string title, Color accent, OrderItemStatus status)
    {
        Title = title;
        Accent = accent;
        Status = status;
        Tickets.CollectionChanged += (_, _) => Count = Tickets.Count;
    }
}