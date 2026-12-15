using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Domain;

namespace Restaurant.Mobile.HostApp.Models;

public sealed partial class ReservationRow : ObservableObject
{
    public Guid ReservationId { get; }
    public DateTime StartsAtUtc { get; }
    public DateTime EndsAtUtc { get; }
    public int DurationMinutes { get; }
    public ReservationStatus Status { get; }
    public string? GuestName { get; }
    public int? GuestCount { get; }
    public string? Phone { get; }

    public string DateText => StartsAtUtc.ToLocalTime().ToString("dd.MM");
    public string TimeRange => $"{StartsAtUtc.ToLocalTime():HH:mm}–{EndsAtUtc.ToLocalTime():HH:mm}";
    public string DurationText
    {
        get
        {
            var h = DurationMinutes / 60;
            var m = DurationMinutes % 60;
            return m == 0 ? $"{h}ч" : $"{h}ч {m}м";
        }
    }

    public string StatusText => Status switch
    {
        ReservationStatus.Confirmed => "Бронь",
        ReservationStatus.Seated => "Занят",
        ReservationStatus.Completed => "Завершён",
        ReservationStatus.NoShow => "Не пришёл",
        ReservationStatus.Cancelled => "Отменён",
        _ => "—",
    };

    public Color StatusColor => Status switch
    {
        ReservationStatus.Confirmed => Color.FromArgb("#F59E0B"),
        ReservationStatus.Seated => Color.FromArgb("#EF4444"),
        _ => Color.FromArgb("#9CA3AF"),
    };

    public string GuestDisplay => string.IsNullOrWhiteSpace(GuestName) ? "—" : GuestName;
    public string GuestCountDisplay => GuestCount is null ? "" : $"{GuestCount} чел.";

    public ReservationRow(Guid reservationId, DateTime startsAtUtc, DateTime endsAtUtc,
        int durationMinutes, ReservationStatus status, string? guestName, int? guestCount, string? phone)
    {
        ReservationId = reservationId;
        StartsAtUtc = startsAtUtc;
        EndsAtUtc = endsAtUtc;
        DurationMinutes = durationMinutes;
        Status = status;
        GuestName = guestName;
        GuestCount = guestCount;
        Phone = phone;
    }
}