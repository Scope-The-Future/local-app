namespace Restaurant.Mobile.WaiterApp.Models;

public sealed record CartLineItem(
    Guid OrderItemId,
    string DishName,
    int Qty,
    decimal UnitPrice,
    string? Notes,
    int? Course,
    short? Seat
)
{
    public decimal TotalPrice => Qty * UnitPrice;
    public string CourseDisplay => Course.HasValue ? $"Курс {Course}" : "Сразу";
    public string SeatDisplay => Seat.HasValue ? $"Место {Seat}" : "Общий";
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
}