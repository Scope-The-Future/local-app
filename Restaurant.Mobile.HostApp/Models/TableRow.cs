using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Domain;

namespace Restaurant.Mobile.HostApp.Models;

public sealed partial class TableRow : ObservableObject
{
    public string TableNumber { get; }
    public int Capacity { get; }

    [ObservableProperty] public partial TableOccupancy Occupancy { get; set; }
    [ObservableProperty] public partial string? ActiveGuest { get; set; }
    [ObservableProperty] public partial DateTime? ActiveUntilUtc { get; set; }
    [ObservableProperty] public partial Guid? ActiveReservationId { get; set; }

    public string OccupancyText => Occupancy switch
    {
        TableOccupancy.Free => "Свободен",
        TableOccupancy.Reserved => "Бронь",
        TableOccupancy.Seated => "Занят",
        _ => "—",
    };

    public Color OccupancyColor => Occupancy switch
    {
        TableOccupancy.Free => Color.FromArgb("#22C55E"),
        TableOccupancy.Reserved => Color.FromArgb("#F59E0B"),
        TableOccupancy.Seated => Color.FromArgb("#EF4444"),
        _ => Color.FromArgb("#9CA3AF"),
    };

    /// <summary>«Занят до 14:30 Иванов» — сводка по активной брони (или пусто, если стол свободен).</summary>
    public string ActiveSummary
    {
        get
        {
            if (ActiveReservationId is null || ActiveUntilUtc is null)
                return Occupancy == TableOccupancy.Free ? "Свободен" : "";
            var until = ActiveUntilUtc.Value.ToLocalTime().ToString("HH:mm");
            var guest = string.IsNullOrWhiteSpace(ActiveGuest) ? "" : $" · {ActiveGuest}";
            return $"{OccupancyText} до {until}{guest}";
        }
    }

    public bool HasActive => ActiveReservationId is not null;

    // Видимость быстрых кнопок на карточке (привязка IsVisible в XAML)
    public bool IsFree => Occupancy == TableOccupancy.Free;
    public bool IsReserved => Occupancy == TableOccupancy.Reserved;
    public bool IsSeated => Occupancy == TableOccupancy.Seated;
    // «Бронь» показываем на свободном/занятом столе; на «Бронь» (Reserved) — вместо неё «Отменить»
    public bool CanBookQuick => Occupancy is not TableOccupancy.Reserved;

    public TableRow(string tableNumber, int capacity, TableOccupancy occupancy,
        string? activeGuest, DateTime? activeUntilUtc, Guid? activeReservationId)
    {
        TableNumber = tableNumber;
        Capacity = capacity;
        Occupancy = occupancy;
        ActiveGuest = activeGuest;
        ActiveUntilUtc = activeUntilUtc;
        ActiveReservationId = activeReservationId;
    }

    // Пересчёт вычисляемых свойств при in-place обновлении (если не заменять строку целиком).
    partial void OnOccupancyChanged(TableOccupancy value)
    {
        OnPropertyChanged(nameof(IsFree));
        OnPropertyChanged(nameof(IsReserved));
        OnPropertyChanged(nameof(IsSeated));
        OnPropertyChanged(nameof(CanBookQuick));
        NotifyDisplay();
    }
    partial void OnActiveGuestChanged(string? value) => NotifyDisplay();
    partial void OnActiveUntilUtcChanged(DateTime? value) => NotifyDisplay();
    partial void OnActiveReservationIdChanged(Guid? value)
    {
        OnPropertyChanged(nameof(HasActive));
        NotifyDisplay();
    }

    private void NotifyDisplay()
    {
        OnPropertyChanged(nameof(OccupancyText));
        OnPropertyChanged(nameof(OccupancyColor));
        OnPropertyChanged(nameof(ActiveSummary));
    }
}