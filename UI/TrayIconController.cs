// iOCR - system tray icon, context menu and About/Settings/Exit actions.
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using iOCR.App;
using ContextMenuStrip = System.Windows.Forms.ContextMenuStrip;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using ToolStripMenuItem = System.Windows.Forms.ToolStripMenuItem;

namespace iOCR.UI;

internal sealed class TrayIconController : IDisposable
{
    private const string IdleIconResource = "iOCR.Assets.app.ico";
    private const string ActiveIconResource = "iOCR.Assets.tray-active.ico";

    private readonly System.Windows.Application _app;
    private readonly MainWindow _window;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Icon _idleIcon;
    private readonly Icon _activeIcon;
    private bool _disposed;

    public TrayIconController(System.Windows.Application app, MainWindow window)
    {
        _app = app;
        _window = window;

        Size iconSize = SystemInformation.SmallIconSize;
        _idleIcon = LoadIcon(IdleIconResource, iconSize);
        _activeIcon = LoadIcon(ActiveIconResource, iconSize);
        _menu = BuildMenu();

        _notifyIcon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = Localization.T("tray_tooltip_stopped"),
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.MouseClick += OnMouseClick;
        _window.ServiceStateChanged += OnServiceStateChanged;
        UpdateIcon(_window.HasRunningService);
    }

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new TrayMenuRenderer(),
            ShowImageMargin = false,
            Font = new Font(SystemFonts.MenuFont?.FontFamily ?? SystemFonts.DefaultFont.FontFamily, 12f, FontStyle.Regular)
        };

        const int itemWidth = 200;
        const int itemHeight = 40;
        var boldFont = new Font(menu.Font, FontStyle.Bold);
        var regularFont = new Font(menu.Font, FontStyle.Regular);

        var settingsItem = new ToolStripMenuItem(Localization.T("tray_settings"))
        {
            Font = boldFont,
            AutoSize = false,
            Width = itemWidth,
            Height = itemHeight,
            Padding = new Padding(10, 0, 10, 0),
            TextAlign = ContentAlignment.MiddleLeft
        };
        settingsItem.Click += (_, _) => Dispatch(_window.ShowSettings);

        var aboutItem = new ToolStripMenuItem(Localization.T("tray_about"))
        {
            Font = regularFont,
            AutoSize = false,
            Width = itemWidth,
            Height = itemHeight,
            Padding = new Padding(10, 0, 10, 0),
            TextAlign = ContentAlignment.MiddleLeft
        };
        aboutItem.Click += (_, _) => Dispatch(ShowAbout);

        var exitItem = new ToolStripMenuItem(Localization.T("tray_exit"))
        {
            Font = regularFont,
            AutoSize = false,
            Width = itemWidth,
            Height = itemHeight,
            Padding = new Padding(10, 0, 10, 0),
            TextAlign = ContentAlignment.MiddleLeft
        };
        exitItem.Click += (_, _) => Dispatch(ExitApplication);

        menu.Items.Add(settingsItem);
        menu.Items.Add(aboutItem);
        menu.Items.Add(new ToolStripSeparator { AutoSize = false, Width = itemWidth, Height = 11 });
        menu.Items.Add(exitItem);
        return menu;
    }

    private static Icon LoadIcon(string resourceName, Size size)
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("Missing tray icon resource: " + resourceName);
        return new Icon(stream, size);
    }

    private void OnMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
            Dispatch(_window.ShowSettings);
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
        _notifyIcon.ContextMenuStrip = null;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _idleIcon.Dispose();
        _activeIcon.Dispose();
    }

    private sealed class TrayColorTable : ProfessionalColorTable
    {
        private static readonly Color Background = Color.FromArgb(0x27, 0x27, 0x27);
        private static readonly Color Hover = Color.FromArgb(0x3D, 0x3D, 0x3D);
        private static readonly Color Pressed = Color.FromArgb(0x35, 0x35, 0x35);
        private static readonly Color Border = Color.FromArgb(0x3A, 0x3A, 0x3A);

        public override Color ToolStripDropDownBackground => Background;
        public override Color ImageMarginGradientBegin => Background;
        public override Color ImageMarginGradientMiddle => Background;
        public override Color ImageMarginGradientEnd => Background;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Border;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Pressed;
        public override Color MenuItemPressedGradientEnd => Pressed;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
    }

    private sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
    {
        public TrayMenuRenderer() : base(new TrayColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled
                ? Color.FromArgb(0xF0, 0xF0, 0xF0)
                : Color.FromArgb(0x88, 0x88, 0x88);
            base.OnRenderItemText(e);
        }
    }
}
