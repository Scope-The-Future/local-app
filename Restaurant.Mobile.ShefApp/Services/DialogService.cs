using System;
using System.Collections.Generic;
using System.Text;

namespace Restaurant.Mobile.ShefApp.Services;

public sealed class DialogService : IDialogService
{
    // Текущая Page для диалогов. Shell.Current.CurrentPage уходит глубже в навигацию; берём Window.Page
    // (корневую), т.к. DisplayAlert всплывает поверх — это и нужно для модальных уведомлений.
    private static Page? CurrentPage => Application.Current?.Windows?.FirstOrDefault()?.Page;

    public Task AlertAsync(string title, string message, string cancel = "OK")
    {
        if (MainThread.IsMainThread)
            return CurrentPage?.DisplayAlertAsync(title, message, cancel) ?? Task.CompletedTask;
        return MainThread.InvokeOnMainThreadAsync(() =>
            CurrentPage?.DisplayAlertAsync(title, message, cancel) ?? Task.CompletedTask);
    }

    public Task<bool> ConfirmAsync(string title, string message, string accept = "Да", string cancel = "Нет")
    {
        if (MainThread.IsMainThread)
            return CurrentPage?.DisplayAlertAsync(title, message, accept, cancel) ?? Task.FromResult(false);
        return MainThread.InvokeOnMainThreadAsync(() =>
            CurrentPage?.DisplayAlertAsync(title, message, accept, cancel) ?? Task.FromResult(false));
    }

    public Task<string?> PromptAsync(string title, string message, string? placeholder = null, string? initialValue = null)
    {
        if (MainThread.IsMainThread)
            return CurrentPage?.DisplayPromptAsync(title, message, placeholder: placeholder, initialValue: initialValue)
                ?? Task.FromResult<string?>(null);
        return MainThread.InvokeOnMainThreadAsync(() =>
            CurrentPage?.DisplayPromptAsync(title, message, placeholder: placeholder, initialValue: initialValue)
                ?? Task.FromResult<string?>(null));
    }
}