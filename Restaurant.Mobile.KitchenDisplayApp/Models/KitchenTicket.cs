using CommunityToolkit.Mvvm.ComponentModel;
using Restaurant.Contracts.Orders.DTO;
using Restaurant.Domain;

namespace Restaurant.Mobile.KitchenDisplayApp.Models;

/// <summary>
/// UI-проекция одной позиции заказа = карточка на доске. Observable: <see cref="Status"/>
/// (меняется событием хаба). Возраст/действие/цвета пересчитываются при смене статуса и по таймеру.
/// </summary>
public sealed partial class KitchenTicket : ObservableObject
{
    public Guid OrderItemId { get; }
    public Guid OrderId { get; }
    public int OrderNumber { get; }
    public string MenuItemName { get; }
    public string StationCode { get; }
    public int Qty { get; }
    public int? Course { get; }
    public short? Seat { get; }
    public string? Notes { get; }
    public string TableDisplay { get; }
    public string SourceDisplay { get; }

    public DateTime CreatedAt { get; }
    public DateTime? AcceptedAt { get; private set; }
    public DateTime? ReadyAt { get; private set; }
    public DateTime? ServedAt { get; private set; }

    [ObservableProperty] public partial OrderItemStatus Status { get; set; }

    /// <summary>true, пока идёт REST-вызов по этой карточке — кнопки выключены (анти-двойной-тап).</summary>
    [ObservableProperty] public partial bool IsBusy { get; set; }

    /// <summary>Биндится на IsEnabled всех кнопок карточки.</summary>
    public bool CanAct => !IsBusy;

    // Вычисляемые (поднимают PropertyChanged через Refresh/UpdateAge).
    public string AgeText { get; private set; } = "--:--";
    public bool IsWarn { get; private set; }
    public string ActionText { get; private set; } = "";
    public Color ActionColor { get; private set; } = Colors.Transparent;
    public Color ActionTextColor { get; private set; } = Color.FromArgb("#0F1115");
    public Color StationColor { get; }
    public string StationLabel { get; }
    public bool HasNotes { get; }
    public string CourseText { get; }
    public string SeatText { get; }
    public bool HasCourse { get; }
    public bool HasSeat { get; }

    private const int WarnAgeSec = 600; // 10 минут в текущей дорожке → красная рамка

    public KitchenTicket(OrderItemDto dto, int orderNumber, string tableDisplay, string sourceDisplay)
    {
        OrderItemId = dto.OrderItemId;
        OrderId = dto.OrderId;
        MenuItemName = dto.MenuItemName;
        StationCode = dto.StationCode;
        Qty = dto.Qty;
        Course = dto.Course;
        Seat = dto.Seat;
        Notes = dto.Notes;
        OrderNumber = orderNumber;
        TableDisplay = tableDisplay;
        SourceDisplay = sourceDisplay;

        CreatedAt = dto.CreatedAt;
        AcceptedAt = dto.AcceptedAt;
        ReadyAt = dto.ReadyAt;
        ServedAt = dto.ServedAt;

        StationLabel = StationCode switch
        {
            "kitchen" => "Кухня",
            "bar" => "Бар",
            "pastry" => "Кондитер.",
            _ => StationCode ?? "—",
        };
        StationColor = StationCode switch
        {
            "kitchen" => Color.FromArgb("#E67E22"),
            "bar" => Color.FromArgb("#3498DB"),
            "pastry" => Color.FromArgb("#E91E63"),
            _ => Color.FromArgb("#6B7280"),
        };
        HasNotes = !string.IsNullOrWhiteSpace(Notes);
        CourseText = Course.HasValue ? $"Курс {Course}" : "";
        SeatText = Seat.HasValue ? $"Место {Seat}" : "";
        HasCourse = Course.HasValue;
        HasSeat = Seat.HasValue;

        Status = dto.Status; // может не вызвать OnStatusChanged, если значение совпало с default
        Refresh();           // поэтому гарантированно пересчитываем явно
    }

    /// <summary>Смена статуса событием хаба: запоминаем таймстамп входа в дорожку (atUtc).</summary>
    public void ApplyStatus(OrderItemStatus newStatus, DateTime? atUtc)
    {
        if (atUtc.HasValue)
        {
            if (newStatus == OrderItemStatus.InProgress) AcceptedAt ??= atUtc;
            else if (newStatus == OrderItemStatus.Ready) ReadyAt ??= atUtc;
            else if (newStatus == OrderItemStatus.Served) ServedAt ??= atUtc;
        }
        Status = newStatus; // → OnStatusChanged → Refresh
    }

    partial void OnStatusChanged(OrderItemStatus value) => Refresh();

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanAct));

    /// <summary>Таймер возраста: вызывается раз в секунду для каждой карточки.</summary>
    public void UpdateAge()
    {
        var anchor = Status switch
        {
            OrderItemStatus.InProgress => AcceptedAt ?? CreatedAt,
            OrderItemStatus.Ready => ReadyAt ?? CreatedAt,
            _ => CreatedAt,
        };
        var sec = (DateTime.UtcNow - anchor).TotalSeconds;
        if (sec < 0) sec = 0;
        var m = (int)sec / 60;
        var s = (int)sec % 60;
        var newAge = $"{m}:{s:D2}";
        var newWarn = sec > WarnAgeSec;

        if (newAge != AgeText) { AgeText = newAge; OnPropertyChanged(nameof(AgeText)); }
        if (newWarn != IsWarn) { IsWarn = newWarn; OnPropertyChanged(nameof(IsWarn)); }
    }

    private void Refresh()
    {
        UpdateAge();
        ActionText = Status switch
        {
            OrderItemStatus.Accepted => "Готовить",
            OrderItemStatus.InProgress => "Готово",
            OrderItemStatus.Ready => "Подано",
            _ => "",
        };
        ActionColor = Status switch
        {
            OrderItemStatus.Accepted => Color.FromArgb("#F59E0B"),
            OrderItemStatus.InProgress => Color.FromArgb("#22C55E"),
            OrderItemStatus.Ready => Color.FromArgb("#3B82F6"),
            _ => Colors.Transparent,
        };
        ActionTextColor = Color.FromArgb("#0F1115");

        OnPropertyChanged(nameof(ActionText));
        OnPropertyChanged(nameof(ActionColor));
        OnPropertyChanged(nameof(ActionTextColor));
    }
}