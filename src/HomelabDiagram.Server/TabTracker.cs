namespace HomelabDiagram.Server;

/// <summary>
/// Counts open editor tabs (one lifetime WebSocket each). In local mode the server stops when the last tab
/// has been gone for <see cref="Grace"/> (a reload reconnects well within that), or when no tab connected
/// within <see cref="FirstConnect"/> after start.
/// </summary>
public sealed class TabTracker : IDisposable
{
    private readonly TimeProvider _time;
    private readonly Action _shutdown;
    private readonly object _lock = new();
    private ITimer? _timer;
    private int _open;
    private bool _everConnected;

    public TimeSpan Grace { get; }
    public TimeSpan FirstConnect { get; }
    public int Open { get { lock (_lock) return _open; } }
    public bool ShutdownRequested { get; private set; }

    public TabTracker(TimeProvider time, Action shutdown, TimeSpan? grace = null, TimeSpan? firstConnect = null)
    {
        _time = time;
        _shutdown = shutdown;
        Grace = grace ?? TimeSpan.FromSeconds(10);
        FirstConnect = firstConnect ?? TimeSpan.FromMinutes(2);
        Arm(FirstConnect);
    }

    public void Connected()
    {
        lock (_lock)
        {
            _open++;
            _everConnected = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    public void Disconnected()
    {
        lock (_lock)
        {
            _open = Math.Max(0, _open - 1);
            if (_open == 0) Arm(Grace);
        }
    }

    private void Arm(TimeSpan due)
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = _time.CreateTimer(_ => Fire(), null, due, Timeout.InfiniteTimeSpan);
        }
    }

    private void Fire()
    {
        lock (_lock)
        {
            if (_open > 0 || ShutdownRequested) return;
            ShutdownRequested = true;
        }
        _shutdown();
    }

    public bool EverConnected { get { lock (_lock) return _everConnected; } }

    public void Dispose()
    {
        lock (_lock) _timer?.Dispose();
    }
}
