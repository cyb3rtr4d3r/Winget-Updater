using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace WingetUpdater.Services;

/// <summary>
/// One running app per user session and install location. A second start asks the first one to show its window.
/// Acquire and dispose on the same thread.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const int AnyProcess = -1;

    private readonly Mutex? _mutex;
    private readonly EventWaitHandle _showEvent;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex? mutex, EventWaitHandle showEvent)
    {
        _mutex = mutex;
        _showEvent = showEvent;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    public static string DefaultName
    {
        get
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToUpperInvariant()));
            return $"Winget-Updater-{Convert.ToHexString(hash)[..16]}";
        }
    }

    /// <param name="askToShow">Ask the running instance to show its window.</param>
    /// <param name="wait">How long to wait for an instance that is just closing.</param>
    /// <returns><c>null</c> when another instance keeps running.</returns>
    public static SingleInstance? TryAcquire(string name, bool askToShow, TimeSpan wait)
    {
        Mutex? mutex = null;
        EventWaitHandle? showEvent = null;
        try
        {
            mutex = new Mutex(false, $@"Local\{name}");
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}-Show");
            if (Wait(mutex, TimeSpan.Zero))
            {
                return new SingleInstance(mutex, showEvent);
            }

            if (askToShow)
            {
                AllowSetForegroundWindow(AnyProcess);
                showEvent.Set();
            }

            if (Wait(mutex, wait))
            {
                return new SingleInstance(mutex, showEvent);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // The other instance runs with higher rights and cannot be asked: a user's own start still opens a window.
            if (askToShow)
            {
                mutex?.Dispose();
                showEvent?.Dispose();
                return new SingleInstance(null, new EventWaitHandle(false, EventResetMode.AutoReset));
            }
        }

        mutex?.Dispose();
        showEvent?.Dispose();
        return null;
    }

    /// <param name="onShowRequested">Called on a thread pool thread.</param>
    public void Listen(Action onShowRequested)
    {
        _registration ??= ThreadPool.RegisterWaitForSingleObject(
            _showEvent,
            (_, _) => onShowRequested(),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _showEvent.Dispose();
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
    }

    private static bool Wait(Mutex mutex, TimeSpan timeout)
    {
        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner crashed; the mutex is ours now.
            return true;
        }
    }
}
