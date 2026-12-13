namespace Restaurant.Server.Sync;

public sealed class SyncState
{
    private volatile bool _isConnected;
    private long _lastHelloOkTicks;
    private long _lastPingTicks;
    private long _lastFrameReceivedTicks;
    private string? _lastDisconnectReason;
    private long _outboxPending;
    private long _outboxSent;
    private long _outboxFailed;
    private string? _lastSendError;
    private long _incomingApplied;
    private long _incomingDuplicate;
    private long _incomingRejected;

    public bool IsConnected => _isConnected;
    public DateTimeOffset? LastHelloOk => ToOffset(_lastHelloOkTicks);
    public DateTimeOffset? LastPing => ToOffset(_lastPingTicks);
    public DateTimeOffset? LastFrameReceived => ToOffset(_lastFrameReceivedTicks);
    public string? LastDisconnectReason => _lastDisconnectReason;
    public long OutboxPending => Interlocked.Read(ref _outboxPending);
    public long OutboxSent => Interlocked.Read(ref _outboxSent);
    public long OutboxFailed => Interlocked.Read(ref _outboxFailed);
    public string? LastSendError => _lastSendError;
    public long IncomingApplied => Interlocked.Read(ref _incomingApplied);
    public long IncomingDuplicate => Interlocked.Read(ref _incomingDuplicate);
    public long IncomingRejected => Interlocked.Read(ref _incomingRejected);

    public void SetConnected()
    {
        _isConnected = true;
        Interlocked.Exchange(ref _lastHelloOkTicks, DateTimeOffset.UtcNow.Ticks);
    }

    public void SetDisconnected(string? reason)
    {
        _isConnected = false;
        _lastDisconnectReason = reason;
    }

    public void TouchPing() => Interlocked.Exchange(ref _lastPingTicks, DateTimeOffset.UtcNow.Ticks);
    public void TouchFrameReceived() => Interlocked.Exchange(ref _lastFrameReceivedTicks, DateTimeOffset.UtcNow.Ticks);

    public void SetOutboxCounts(long pending, long sent, long failed)
    {
        Interlocked.Exchange(ref _outboxPending, pending);
        Interlocked.Exchange(ref _outboxSent, sent);
        Interlocked.Exchange(ref _outboxFailed, failed);
    }

    public void SetLastSendError(string? err) => _lastSendError = err;

    public void IncIncomingApplied() => Interlocked.Increment(ref _incomingApplied);
    public void IncIncomingDuplicate() => Interlocked.Increment(ref _incomingDuplicate);
    public void IncIncomingRejected() => Interlocked.Increment(ref _incomingRejected);

    private static DateTimeOffset? ToOffset(long ticks) =>
        ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
}