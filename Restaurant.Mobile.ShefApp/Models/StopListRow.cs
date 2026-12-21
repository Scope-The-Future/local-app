using CommunityToolkit.Mvvm.ComponentModel;

namespace Restaurant.Mobile.ShefApp.Models;

public sealed partial class StopListRow : ObservableObject
{
    public Guid DishId { get; }
    public string Name { get; }
    public string Code { get; }
    public string Category { get; }

    [ObservableProperty] public partial bool IsStopped { get; set; }
    [ObservableProperty] public partial string? Reason { get; set; }

    /// <summary>Цвет бейджа: зелёный (доступно) / красный (стоп).</summary>
    public Color StateColor => IsStopped ? Color.FromArgb("#EF4444") : Color.FromArgb("#22C55E");
    public string StateText => IsStopped ? "В стопе" : "Доступно";

    /// <summary>Текст кнопки-тоггла: «В стоп» / «Вернуть».</summary>
    public string ToggleText => IsStopped ? "Вернуть" : "В стоп";

    /// <summary>Сводка строки для отображения: имя + причина (если в стопе).</summary>
    public string Summary => IsStopped
        ? (string.IsNullOrWhiteSpace(Reason) ? Name : $"{Name} · {Reason}")
        : Name;

    public StopListRow(Guid dishId, string name, string code, string category, bool isStopped, string? reason)
    {
        DishId = dishId;
        Name = name;
        Code = code;
        Category = category;
        IsStopped = isStopped;
        Reason = reason;
    }

    partial void OnIsStoppedChanged(bool value) => NotifyDisplay();
    partial void OnReasonChanged(string? value) => NotifyDisplay();

    private void NotifyDisplay()
    {
        OnPropertyChanged(nameof(StateColor));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(ToggleText));
        OnPropertyChanged(nameof(Summary));
    }
}