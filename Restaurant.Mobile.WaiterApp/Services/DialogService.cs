namespace Restaurant.Mobile.WaiterApp.Services;

public class DialogService : IDialogService
{
    public async Task ShowAlertAsync(string title, string message, string cancel = "OK")
    {
        var currentPage = Application.Current?.Windows[0]?.Page;
        if (currentPage is not null)
        {
            await currentPage.DisplayAlertAsync(title, message, cancel);
        }
    }
}