using Velopack;
using WingetUpdater.Services;

namespace WingetUpdater;

public static class Program
{
    /// <summary>Starts hidden in the notification area.</summary>
    public const string BackgroundArgument = "--background";

    private static readonly TimeSpan BackgroundWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan UserWait = TimeSpan.FromSeconds(1);

    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ => new AutoStartService().TryUnregister())
            .Run();

        bool inBackground = args.Contains(BackgroundArgument, StringComparer.OrdinalIgnoreCase);
        using var instance = SingleInstance.TryAcquire(
            SingleInstance.DefaultName,
            askToShow: !inBackground,
            wait: inBackground ? BackgroundWait : UserWait);
        if (instance is null)
        {
            return;
        }

        var app = new App(instance, inBackground);
        app.InitializeComponent();
        app.Run();
    }
}
