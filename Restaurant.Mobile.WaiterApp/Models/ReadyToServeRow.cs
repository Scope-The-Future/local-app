using CommunityToolkit.Mvvm.ComponentModel;

namespace Restaurant.Mobile.WaiterApp.Models;

public sealed partial class ReadyToServeRow : ObservableObject
{
    public Guid OrderItemId { get; }       // Guid.Empty, если IsWholeOrder
    public Guid OrderId { get; }
    public int OrderNumber { get; }
    public string TableDisplay { get; }
    public string? MenuItemName { get; }   // null при IsWholeOrder
    public int Qty { get; }                // 0 при IsWholeOrder
    public int? Course { get; }
    public short? Seat { get; }
    public bool IsWholeOrder { get; }

    [ObservableProperty] public partial bool IsBusy { get; set; }

    public bool CanAct => !IsBusy;
    public string CourseText { get; }
    public string SeatText { get; }
    public bool HasCourse { get; }
    public bool HasSeat { get; }
    public bool HasDish => !IsWholeOrder && !string.IsNullOrWhiteSpace(MenuItemName);

    public ReadyToServeRow(Guid itemId, Guid orderId, int number, string table,
        string? dish, int qty, int? course, short? seat, bool whole)
    {
        OrderItemId = itemId;
        OrderId = orderId;
        OrderNumber = number;
        TableDisplay = table;
        MenuItemName = dish;
        Qty = qty;
        Course = course;
        Seat = seat;
        IsWholeOrder = whole;
        CourseText = course.HasValue ? $"Курс {course}" : "";
        SeatText = seat.HasValue ? $"Место {seat}" : "";
        HasCourse = course.HasValue;
        HasSeat = seat.HasValue;
    }

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanAct));
}