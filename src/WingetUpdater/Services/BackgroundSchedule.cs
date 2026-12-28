namespace WingetUpdater.Services;

/// <summary>
/// Decides what is due on each tick. Works with wall-clock time only: a jump between ticks means the computer slept,
/// and the overdue work then starts after a random delay.
/// </summary>
public sealed class BackgroundSchedule
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan StatusInterval = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan WingetInterval = TimeSpan.FromHours(24);
    public static readonly TimeSpan WingetRetryInterval = TimeSpan.FromHours(4);
    public static readonly TimeSpan AppUpdateInterval = TimeSpan.FromHours(24);
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan WakeGap = TimeSpan.FromMinutes(3);

    private readonly Func<TimeSpan> _randomDelay;
    private DateTimeOffset _lastTick;
    private DateTimeOffset _notBefore;
    private DateTimeOffset? _lastStatus;
    private DateTimeOffset? _lastWingetAttempt;
    private DateTimeOffset? _lastAppUpdate;

    public BackgroundSchedule(DateTimeOffset now, bool startedInBackground, Func<TimeSpan>? randomDelay = null)
    {
        _randomDelay = randomDelay ?? (() => MaxDelay * Random.Shared.NextDouble());
        _lastTick = now;

        // Sign-in is as busy as waking up.
        _notBefore = startedInBackground ? now + _randomDelay() : now;
    }

    public void Tick(DateTimeOffset now)
    {
        if ((now - _lastTick).Duration() > WakeGap)
        {
            _notBefore = now + _randomDelay();
        }

        _lastTick = now;
    }

    /// <summary>The window has just run all checks itself.</summary>
    public void MarkAllDone(DateTimeOffset now) => _lastStatus = _lastWingetAttempt = _lastAppUpdate = now;

    public bool TakeStatus(DateTimeOffset now) => Take(ref _lastStatus, now, StatusInterval);

    public bool TakeAppUpdate(DateTimeOffset now) => Take(ref _lastAppUpdate, now, AppUpdateInterval);

    public bool TakeWinget(DateTimeOffset now, DateTimeOffset? lastSuccess) =>
        IsDue(lastSuccess, now, WingetInterval) && Take(ref _lastWingetAttempt, now, WingetRetryInterval);

    private bool Take(ref DateTimeOffset? last, DateTimeOffset now, TimeSpan interval)
    {
        if (now < _notBefore || !IsDue(last, now, interval))
        {
            return false;
        }

        last = now;
        return true;
    }

    // A time in the future comes from a wrong clock and must not block the check.
    private static bool IsDue(DateTimeOffset? last, DateTimeOffset now, TimeSpan interval) =>
        last is null || now - last >= interval || last > now;
}
