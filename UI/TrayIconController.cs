// iOCR - system tray icon, Fluent context menu and About/Settings/Exit actions.
using System.Drawing;
using System.Reflection;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Forms;
using iOCR.App;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Localization = iOCR.App.Localization;
using MenuItem = System.Windows.Controls.MenuItem;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace iOCR.UI;

internal sealed class TrayIconController : IDisposable
{
    private const string IdleIconResource = "iOCR.Assets.app.ico";
    private const string ActiveIconResource = "iOCR.Assets.tray-active.ico";

    private readonly System.Windows.Application _app;
    private readonly MainWindow _window;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenu _menu;
    private readonly Window _menuHost;
    private readonly Icon _idleIcon;
    private readonly Icon _activeIcon;
    private bool _disposed;

    public TrayIconController(System.Windows.Application app, MainWindow window)
    {
        _app = app;
        _window = window;

        System.Drawing.Size iconSize = SystemInformation.SmallIconSize;
        _idleIcon = LoadIcon(IdleIconResource, iconSize);
        _activeIcon = LoadIcon(ActiveIconResource, iconSize);
        _menuHost = CreateMenuHost();
        _menu = BuildMenu();
        // Anchoring to the helper window lets the Fluent implicit styles of
        // ContextMenu/MenuItem resolve even while the main window is hidden.
        _menu.PlacementTarget = _menuHost;

        _notifyIcon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = Localization.T("tray_tooltip_stopped"),
            Visible = true
        };
        _notifyIcon.MouseClick += OnMouseClick;
        _window.ServiceStateChanged += OnServiceStateChanged;
        UpdateIcon(_window.HasRunningService);
    }

    private static Window CreateMenuHost()
    {
        // The Fluent ContextMenu needs a live WPF anchor window. The main window
        // can be hidden in the tray, so use a tiny invisible helper window parked
        // far off-screen as the placement target.
        var host = new Window
        {
            Width = 1,
            Height = 1,
            Title = string.Empty,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            // WPF-UI's implicit Window style sets AllowsTransparency=true; a
            // local value blocks it from being applied after the hwnd exists.
            AllowsTransparency = false,
            Left = -32000,
            Top = -32000
        };
        host.Show();
        host.Visibility = Visibility.Hidden;
        return host;
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();

        menu.Items.Add(CreateItem(SymbolRegular.Settings20, Localization.T("tray_settings"), _window.ShowSettings));
        menu.Items.Add(CreateItem(SymbolRegular.Info20, Localization.T("tray_about"), ShowAbout));
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(CreateItem(SymbolRegular.Power20, Localization.T("tray_exit"), ExitApplication));
        return menu;
    }

    private static MenuItem CreateItem(SymbolRegular symbol, string header, Action action)
    {
        var item = new MenuItem
        {
            Icon = new SymbolIcon { Symbol = symbol },
            Header = header
        };
        item.Click += (_, _) => action();
        return item;
    }

    private static Icon LoadIcon(string resourceName, System.Drawing.Size size)
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("Missing tray icon resource: " + resourceName);
        return new Icon(stream, size);
    }

    private void OnMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            Dispatch(_window.ShowSettings);
            return;
        }
        if (e.Button == MouseButtons.Right)
            Dispatch(OpenContextMenu);
    }

    private void OpenContextMenu()
    {
        if (_disposed)
            return;
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    private void OnServiceStateChanged(bool running) => Dispatch(() => UpdateIcon(running));

    private void UpdateIcon(bool running)
    {
        if (_disposed)
            return;
        _notifyIcon.Icon = running ? _activeIcon : _idleIcon;
        _notifyIcon.Text = Localization.T(running ? "tray_tooltip_running" : "tray_tooltip_stopped");
    }

    private void ShowAbout()
    {
        if (_disposed)
            return;
        var about = new AboutWindow();
        if (_window.IsVisible)
        {
            about.Owner = _window;
            about.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner;
        }
        about.ShowDialog();
    }

    private void ExitApplication()
    {
        if (_disposed)
            return;
        if (!_window.ConfirmAndPrepareExit())
            return;
        Dispose();
        _app.Shutdown();
    }

    private void Dispatch(Action action)
    {
        if (_disposed)
            return;
        _window.Dispatcher.BeginInvoke(action);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _window.ServiceStateChanged -= OnServiceStateChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.MouseClick -= OnMouseClick;
        _notifyIcon.Dispose();
        _menu.IsOpen = false;
        _menuHost.Close();
        _idleIcon.Dispose();
        _activeIcon.Dispose();
    }
}
