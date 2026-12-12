namespace Restaurant.Mobile.WaiterApp.Models;

public sealed record CartLine(
    Guid LineId,
    Guid MenuItemId,
    string DishName,
    decimal DisplayPrice,
    int Qty,
    int? Course,
    short? Seat,
    string? Notes)
{
    public decimal TotalPrice => Qty * DisplayPrice;
    public string CourseDisplay => Course.HasValue ? $"Курс {Course}" : "Сразу";
    public string SeatDisplay => Seat.HasValue ? $"Место {Seat}" : "Общий";
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
}