namespace Restaurant.Mobile.ShefApp.Services;

public interface IDialogService
{
    /// <summary>Показать короткое уведомление (OK).</summary>
    Task AlertAsync(string title, string message, string cancel = "OK");

    /// <summary>Да/Нет. true — подтверждение.</summary>
    Task<bool> ConfirmAsync(string title, string message, string accept = "Да", string cancel = "Нет");

    /// <summary>Ввести текст (prompt). null — отмена.</summary>
    Task<string?> PromptAsync(string title, string message, string? placeholder = null, string? initialValue = null);
}