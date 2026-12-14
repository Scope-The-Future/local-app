using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Domain;

namespace Restaurant.Mobile.WaiterApp.Models;

public sealed partial class WaiterItemRow : ObservableObject
{
    public Guid OrderItemId { get; }
    public string MenuItemName { get; }
    public int Qty { get; }
    public int? Course { get; }
    public short? Seat { get; }
    public string? Notes { get; }

    [ObservableProperty] public partial OrderItemStatus Status { get; set; }

    public string StatusText { get; private set; } = "";
    public Color StatusColor { get; private set; } = Colors.Gray;
    public string CourseText { get; }
    public string SeatText { get; }
    public bool HasCourse { get; }
    public bool HasSeat { get; }
    public bool HasNotes { get; }

    public WaiterItemRow(Guid itemId, string name, int qty, int? course, short? seat, string? notes, OrderItemStatus status)
    {
        OrderItemId = itemId;
        MenuItemName = name;
        Qty = qty;
        Course = course;
        Seat = seat;
        Notes = notes;
        CourseText = course.HasValue ? $"Курс {course}" : "";
        SeatText = seat.HasValue ? $"Место {seat}" : "";
        HasCourse = course.HasValue;
        HasSeat = seat.HasValue;
        HasNotes = !string.IsNullOrWhiteSpace(notes);

        Status = status;
        RefreshStatus();
    }

    partial void OnStatusChanged(OrderItemStatus value) => RefreshStatus();

    private void RefreshStatus()
    {
        (StatusText, StatusColor) = Status switch
        {
            OrderItemStatus.Accepted => ("В очереди", Color.FromArgb("#9AA3B2")),
            OrderItemStatus.InProgress => ("Готовится", Color.FromArgb("#F59E0B")),
            OrderItemStatus.Ready => ("Готово", Color.FromArgb("#22C55E")),
            OrderItemStatus.Served => ("Подано", Color.FromArgb("#3B82F6")),
            OrderItemStatus.Cancelled => ("Отменён", Color.FromArgb("#EF4444")),
            _ => ("—", Color.FromArgb("#9AA3B2")),
        };
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusColor));
    }
}