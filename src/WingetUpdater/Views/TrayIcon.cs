using System.IO;
using System.Windows.Forms;
using WingetUpdater.Services;
using WingetUpdater.ViewModels;

namespace WingetUpdater.Views;

/// <summary>The only place that touches Windows Forms: icon in the notification area, its menu and notifications.</summary>
public sealed class TrayIcon : IDisposable
{
    private const int MaxTitleLength = 63;
    private const int MaxTextLength = 255;
    private const int ShowMilliseconds = 10_000;

    private readonly System.Drawing.Icon _image;
    private readonly ContextMenuStrip _menu;
    private readonly NotifyIcon _icon;
    private AppPage? _notificationPage;

    public TrayIcon(Stream iconStream)
    {
        _image = new System.Drawing.Icon(iconStream, SystemInformation.SmallIconSize);

        // System colors with matching text stay readable in both Windows themes and in high contrast.
        _menu = new ContextMenuStrip { RenderMode = ToolStripRenderMode.System, ShowImageMargin = false };
        var open = _menu.Items.Add("Otevřít", null, (_, _) => OpenRequested?.Invoke(null));
        open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
        _menu.Items.Add("Zkontrolovat", null, (_, _) => CheckRequested?.Invoke());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Ukončit", null, (_, _) => ExitRequested?.Invoke());

        _icon = new NotifyIcon
        {
            Icon = _image,
            Text = "Winget-Updater",
            ContextMenuStrip = _menu
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                OpenRequested?.Invoke(null);
            }
        };
        _icon.BalloonTipClicked += (_, _) => OpenRequested?.Invoke(_notificationPage);
    }

    /// <summary>The page to show, or <c>null</c> to leave the current one.</summary>
    public event Action<AppPage?>? OpenRequested;

    public event Action? CheckRequested;

    public event Action? ExitRequested;

    public bool IsVisible
    {
        get => _icon.Visible;
        set => _icon.Visible = value;
    }

    public IReadOnlyList<string> MenuTexts => _menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text ?? string.Empty).ToList();

    public void Notify(AppNotification notification)
    {
        if (!_icon.Visible)
        {
            return;
        }

        _notificationPage = notification.Page;
        _icon.ShowBalloonTip(
            ShowMilliseconds,
            Shorten(notification.Title, MaxTitleLength),
            Shorten(notification.Text, MaxTextLength),
            ToolTipIcon.Info);
    }

    public void Dispose()
    {
        // Hidden first, otherwise a dead icon stays until the mouse passes over it.
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _image.Dispose();
    }

    public static string Shorten(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…";
}
