using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Restaurant.Domain;
using Restaurant.Mobile.HostApp.Models;
using Restaurant.Mobile.HostApp.Services;
using Restaurant.Mobile.HostApp.Views;
using System.Collections.ObjectModel;

namespace Restaurant.Mobile.HostApp.ViewModels;

public sealed partial class ChartsViewModel : ObservableObject
{
    private readonly IBookingService _svc;

    public IBookingService Booking => _svc;

    public ObservableCollection<OccupancySegment> Segments { get; } = new();
    public ObservableCollection<HourlyBar> Bars { get; } = new();

    public OccupancyDonutDrawable DonutDrawable { get; } = new();
    public HourlyBarsDrawable BarsDrawable { get; } = new();

    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string ErrorMessage { get; set; } = "";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    [ObservableProperty] public partial string PeriodLabel { get; set; } = "";

    /// <summary>Донат нужно перерисовать (новый набор сегментов) — триггер для code-behind Invalidate.</summary>
    public event Action? DonutChanged;
    public event Action? BarsChanged;

    public ChartsViewModel(IBookingService svc)
    {
        _svc = svc;
        _svc.Tables.CollectionChanged += (_, _) => RebuildDonut();
        RebuildDonut();
    }

    /// <summary>Срабатывает по OnAppearing (вход на вкладку) и кнопке «Обновить».</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            await _svc.RefreshAsync();
            await RebuildHourlyBarsAsync();
        }
        finally { IsBusy = false; }
    }

    private void RebuildDonut()
    {
        var free = _svc.Tables.Count(t => t.Occupancy == TableOccupancy.Free);
        var reserved = _svc.Tables.Count(t => t.Occupancy == TableOccupancy.Reserved);
        var seated = _svc.Tables.Count(t => t.Occupancy == TableOccupancy.Seated);
        var total = free + reserved + seated;

        var list = new List<OccupancySegment>
        {
            new("Свободны", Color.FromArgb("#22C55E"), free),
            new("Бронь", Color.FromArgb("#F59E0B"), reserved),
            new("Заняты", Color.FromArgb("#EF4444"), seated),
        };

        MainThread.BeginInvokeOnMainThread(() =>
        {
            Segments.Clear();
            foreach (var s in list) Segments.Add(s);
            DonutDrawable.Segments = list;
            DonutDrawable.Total = total;
            DonutChanged?.Invoke();
        });
    }

    private async Task RebuildHourlyBarsAsync()
    {
        try
        {
            var todayLocal = DateTime.Today; // 00:00 local
            var fromUtc = TimeZoneInfo.ConvertTimeToUtc(todayLocal);
            var toUtc = fromUtc.AddDays(1);

            // Окна [start,end) в UTC для всех столов + активных броней.
            var windows = new List<(DateTime StartsAtUtc, DateTime EndsAtUtc)>();
            foreach (var row in _svc.Tables.ToList())
            {
                var reservations = await _svc.ListReservationsAsync(row.TableNumber, fromUtc, toUtc);
                foreach (var r in reservations)
                {
                    if (r.Status is not (ReservationStatus.Confirmed or ReservationStatus.Seated)) continue;
                    windows.Add((r.StartsAtUtc, r.EndsAtUtc));
                }
            }

            // Для каждого локального часа today считаем число окон, пересекающих [h:00, h:00+1h) (в UTC).
            var hourCounts = new int[24];
            for (var h = 0; h < 24; h++)
            {
                var hourStartLocal = todayLocal.AddHours(h);
                var hourEndLocal = hourStartLocal.AddHours(1);
                var hsUtc = TimeZoneInfo.ConvertTimeToUtc(hourStartLocal);
                var heUtc = TimeZoneInfo.ConvertTimeToUtc(hourEndLocal);
                // Пересечение half-open [hs, he) ∩ [start, end): start < he && hs < end.
                hourCounts[h] = windows.Count(w => w.StartsAtUtc < heUtc && hsUtc < w.EndsAtUtc);
            }

            var maxCount = hourCounts.Max() is { } mx && mx > 0 ? mx : 1;
            var accent = Color.FromArgb("#2563EB");
            var bars = Enumerable.Range(0, 24)
                .Select(h => new HourlyBar(h, hourCounts[h], accent))
                .ToList();

            MainThread.BeginInvokeOnMainThread(() =>
            {
                Bars.Clear();
                foreach (var b in bars) Bars.Add(b);
                BarsDrawable.Bars = bars;
                BarsDrawable.MaxCount = maxCount;
                PeriodLabel = $"Сегодня · {todayLocal:dd.MM.yyyy}";
                BarsChanged?.Invoke();
            });
        }
        catch (Exception ex)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                ErrorMessage = "График по часам: " + ex.Message;
                OnPropertyChanged(nameof(HasError));
            });
        }
    }
}