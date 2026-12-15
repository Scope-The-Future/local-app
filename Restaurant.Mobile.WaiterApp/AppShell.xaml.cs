using Restaurant.Mobile.WaiterApp.Services;
using Restaurant.Mobile.WaiterApp.Views;
using System.ComponentModel;

namespace Restaurant.Mobile.WaiterApp;

public partial class AppShell : Shell
{
    private IOrderBoardService? _board;
    public AppShell()
    {
        InitializeComponent();
        Routing.RegisterRoute("dishdetail", typeof(DishDetailPage));

        Loaded += OnLoaded;
        TryAttachBoard();
    }

    private void OnLoaded(object? sender, EventArgs e) => TryAttachBoard();

    private void TryAttachBoard()
    {
        if (_board is not null) return;
        _board = IPlatformApplication.Current?.Services?.GetService<IOrderBoardService>();
        if (_board is null) return;

        ((INotifyPropertyChanged)_board).PropertyChanged += OnBoardPropertyChanged;
        UpdateServeBadge();
    }

    private void OnBoardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IOrderBoardService.ReadyCount))
            UpdateServeBadge();
    }

    private void UpdateServeBadge()
    {
        var board = _board;
        if (board is null) return;
        var n = board.ReadyCount;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _serveTab?.Title = n > 0 ? $"Подача({n})" : "Подача";
        });
    }
}
