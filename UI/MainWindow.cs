// iOCR - settings and service control window.
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using iOCR.App;
using iOCR.Services;
using Button = Wpf.Ui.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using ControlAppearance = Wpf.Ui.Controls.ControlAppearance;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Localization = iOCR.App.Localization;
using MessageBox = System.Windows.MessageBox;
using NumberBox = Wpf.Ui.Controls.NumberBox;
using Orientation = System.Windows.Controls.Orientation;
using ProgressBar = System.Windows.Controls.ProgressBar;
using TextBlock = Wpf.Ui.Controls.TextBlock;
using ToggleSwitch = Wpf.Ui.Controls.ToggleSwitch;
using TextBox = Wpf.Ui.Controls.TextBox;
using TitleBar = Wpf.Ui.Controls.TitleBar;
using VerticalAlignment = System.Windows.VerticalAlignment;
using WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType;
using WindowCornerPreference = Wpf.Ui.Controls.WindowCornerPreference;

namespace iOCR.UI;

/// <summary>Main window: configure OCR model and start/stop the OpenAI-compatible and MCP HTTP services.</summary>
public sealed class MainWindow : FluentWindow
{
    private sealed class OptionItem
    {
        public string Value { get; init; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public override string ToString() => Text;
    }

    private sealed class ServiceWidgets
    {
        public ServiceWidgets(OcrHttpService service, ServiceEndpointSettings settings)
        {
            Service = service;
            Settings = settings;
        }

        public OcrHttpService Service { get; }
        public ServiceEndpointSettings Settings { get; }
        public ComboBox IpCombo { get; } = new();
        public NumberBox PortBox { get; } = new();
        public TextBox KeyBox { get; } = new();
        public Button GenerateKeyButton { get; } = new();
        public Button ToggleButton { get; } = new();
        public Button CopyConfigButton { get; } = new();
        public TextBlock StatusText { get; } = new();
        public TextBlock EndpointText { get; } = new();
        public DispatcherTimer CopyFeedbackTimer { get; } = new() { Interval = TimeSpan.FromSeconds(1.8) };
    }

    private readonly AppSettings _settings;
    private readonly AppSettings _savedSettings;
    private readonly ComboBox _modelCombo = new();
    private readonly NumberBox _cacheBox = new();
    private readonly Dictionary<string, Button> _downloadButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Button _cancelDownloadButton = new();
    private readonly TextBox _proxyBox = new();
    private readonly TextBlock _downloadStatusText = new();
    private readonly ProgressBar _downloadProgress = new();
    private readonly ToggleSwitch _startWithSystemToggle = new();
    private readonly ToggleSwitch _autoStartServicesToggle = new();
    private readonly ToggleSwitch _autoUpdateToggle = new();
    private readonly Button _checkUpdateButton = new();
    private readonly TextBlock _footerText = new();
    private readonly ServiceWidgets _openAi;
    private readonly ServiceWidgets _mcp;
    private readonly DispatcherTimer _footerResetTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly DispatcherTimer _autoUpdateTimer = new();
    private bool _loading;
    private bool _allowClose;
    private bool _reportedRunningState;
    private bool _updateCheckInProgress;
    private bool _modelDownloadInProgress;
    private bool _refreshingModelAvailability;
    private CancellationTokenSource? _downloadCts;

    public event Action<bool>? ServiceStateChanged;

    public bool HasRunningService => _openAi.Service.IsRunning || _mcp.Service.IsRunning;

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        _savedSettings = settings.Clone();
        _openAi = new ServiceWidgets(new OcrHttpService(OcrServiceKind.OpenAi), settings.OpenAi);
        _mcp = new ServiceWidgets(new OcrHttpService(OcrServiceKind.Mcp), settings.Mcp);

        Title = Localization.T("app_title");
        Width = 760;
        Height = 930;
        MinWidth = 720;
        MinHeight = 700;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowBackdropType = WindowBackdropType.None;
        WindowCornerPreference = WindowCornerPreference.Round;
        ExtendsContentIntoTitleBar = true;
        Background = UiTheme.WindowBackground;
        Foreground = UiTheme.Text;
        FontFamily = AppFonts.UiFamily;
        FontSize = 13;
        UseLayoutRounding = true;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;

        BuildUi();
        LoadSettingsIntoUi();
        _footerResetTimer.Tick += (_, _) =>
        {
            _footerResetTimer.Stop();
            ResetFooterText();
        };
        _autoUpdateTimer.Tick += OnAutoUpdateTimerTick;
        Loaded += (_, _) =>
        {
            AutoStartServicesOnLaunch();
            ScheduleAutoUpdate(TimeSpan.FromSeconds(3));
        };
    }

    private void BuildUi()
    {
        var root = new StackPanel { Margin = new Thickness(20, 12, 20, 18) };

        var header = new TextBlock
        {
            Text = "iOCR",
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.Text
        };
        root.Children.Add(header);
        root.Children.Add(new TextBlock
        {
            Text = Localization.T("subtitle"),
            Foreground = UiTheme.SecondaryText,
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 12)
        });

        root.Children.Add(BuildOcrSection());
        root.Children.Add(BuildGeneralSection());
        root.Children.Add(BuildServiceSection(
            "openai_title",
            "openai_desc",
            _openAi,
            "/v1/chat/completions"));
        root.Children.Add(BuildServiceSection(
            "mcp_title",
            "mcp_desc",
            _mcp,
            "/mcp"));
        root.Children.Add(BuildBottomBar());

        var titleBar = new TitleBar
        {
            Title = Title,
            Height = 42,
            Background = UiTheme.WindowBackground,
            Foreground = UiTheme.Text,
            ShowMinimize = true,
            ShowMaximize = true,
            ShowClose = true
        };

        var scrollViewer = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root
        };

        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(titleBar, 0);
        shell.Children.Add(titleBar);
        Grid.SetRow(scrollViewer, 1);
        shell.Children.Add(scrollViewer);
        Content = shell;
    }

    private Border BuildOcrSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("section_ocr"));

        var row = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

        var modelLabel = FieldLabel("ocr_model");
        Grid.SetColumn(modelLabel, 0);
        row.Children.Add(modelLabel);

        _modelCombo.MinHeight = 32;
        _modelCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        foreach (var profile in ModelCatalog.Profiles)
        {
            _modelCombo.Items.Add(new OptionItem
            {
                Value = profile.Id,
                Text = Localization.T("ocr_model_" + profile.Id)
            });
        }
        Grid.SetColumn(_modelCombo, 1);
        row.Children.Add(_modelCombo);

        var cacheLabel = FieldLabel("ocr_model_cache");
        Grid.SetColumn(cacheLabel, 3);
        row.Children.Add(cacheLabel);

        UiTheme.ConfigureNumberBox(_cacheBox, OcrEngineService.MinOcrModelCacheMinutes,
            OcrEngineService.MaxOcrModelCacheMinutes, 5);
        _cacheBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(_cacheBox, 4);
        row.Children.Add(_cacheBox);
        panel.Children.Add(row);

        panel.Children.Add(new TextBlock
        {
            Text = Localization.T("ocr_model_cache_hint"),
            Foreground = UiTheme.SecondaryText,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });

        // Model package download row (small / medium / server).
        var downloadRow = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        downloadRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) });
        downloadRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var downloadLabel = new TextBlock
        {
            Text = Localization.T("model_download"),
            FontSize = 12,
            Foreground = UiTheme.SecondaryText,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(downloadLabel, 0);
        downloadRow.Children.Add(downloadLabel);

        var buttonPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var profile in ModelCatalog.Profiles.Where(p => !p.Bundled))
        {
            var button = new Button
            {
                MinHeight = 32,
                MinWidth = 112,
                Margin = new Thickness(0, 0, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            string profileId = profile.Id;
            button.Click += (_, _) => StartModelDownload(profileId);
            _downloadButtons[profileId] = button;
            buttonPanel.Children.Add(button);
        }

        _cancelDownloadButton.Content = Localization.T("model_download_cancel");
        _cancelDownloadButton.MinHeight = 32;
        _cancelDownloadButton.MinWidth = 104;
        _cancelDownloadButton.HorizontalAlignment = HorizontalAlignment.Left;
        _cancelDownloadButton.Click += (_, _) => _downloadCts?.Cancel();
        buttonPanel.Children.Add(_cancelDownloadButton);

        Grid.SetColumn(buttonPanel, 1);
        downloadRow.Children.Add(buttonPanel);
        panel.Children.Add(downloadRow);

        _downloadStatusText.FontSize = 11;
        _downloadStatusText.TextWrapping = TextWrapping.Wrap;
        _downloadStatusText.Margin = new Thickness(126, 6, 0, 0);
        panel.Children.Add(_downloadStatusText);

        _downloadProgress.Height = 4;
        _downloadProgress.Minimum = 0;
        _downloadProgress.Maximum = 100;
        _downloadProgress.Margin = new Thickness(0, 8, 0, 0);
        _downloadProgress.Visibility = Visibility.Collapsed;
        panel.Children.Add(_downloadProgress);

        // Proxy configuration row.
        var proxyRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        proxyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) });
        proxyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var proxyLabel = FieldLabel("model_download_proxy");
        Grid.SetColumn(proxyLabel, 0);
        proxyRow.Children.Add(proxyLabel);

        _proxyBox.MinHeight = 32;
        _proxyBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        _proxyBox.VerticalContentAlignment = VerticalAlignment.Center;
        _proxyBox.ToolTip = Localization.T("model_download_proxy_hint");
        _proxyBox.TextChanged += (_, _) =>
        {
            if (!_loading)
                _settings.DownloadProxy = _proxyBox.Text.Trim();
        };
        Grid.SetColumn(_proxyBox, 1);
        proxyRow.Children.Add(_proxyBox);
        panel.Children.Add(proxyRow);

        panel.Children.Add(new TextBlock
        {
            Text = Localization.T("model_download_proxy_hint"),
            Foreground = UiTheme.SecondaryText,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });

        _modelCombo.SelectionChanged += (_, _) => OnOcrModelChanged();
        _cacheBox.ValueChanged += (_, _) => OnOcrCacheChanged();
        return CreateSectionBorder(panel);
    }

    private Border BuildGeneralSection()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("section_general"));

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _startWithSystemToggle.Content = Localization.T("start_with_system");
        _startWithSystemToggle.ToolTip = Localization.T("start_with_system_tooltip");
        _startWithSystemToggle.VerticalAlignment = VerticalAlignment.Center;
        _startWithSystemToggle.Checked += (_, _) => OnGeneralOptionChanged();
        _startWithSystemToggle.Unchecked += (_, _) => OnGeneralOptionChanged();
        Grid.SetColumn(_startWithSystemToggle, 0);
        row.Children.Add(_startWithSystemToggle);

        _autoStartServicesToggle.Content = Localization.T("auto_start_services");
        _autoStartServicesToggle.ToolTip = Localization.T("auto_start_services_tooltip");
        _autoStartServicesToggle.VerticalAlignment = VerticalAlignment.Center;
        _autoStartServicesToggle.Checked += (_, _) => OnGeneralOptionChanged();
        _autoStartServicesToggle.Unchecked += (_, _) => OnGeneralOptionChanged();
        Grid.SetColumn(_autoStartServicesToggle, 2);
        row.Children.Add(_autoStartServicesToggle);

        _autoUpdateToggle.Content = Localization.T("auto_update");
        _autoUpdateToggle.ToolTip = Localization.T("auto_update_tooltip");
        _autoUpdateToggle.VerticalAlignment = VerticalAlignment.Center;
        _autoUpdateToggle.Checked += (_, _) => OnGeneralOptionChanged();
        _autoUpdateToggle.Unchecked += (_, _) => OnGeneralOptionChanged();
        Grid.SetColumn(_autoUpdateToggle, 4);
        row.Children.Add(_autoUpdateToggle);

        _checkUpdateButton.Content = Localization.T("check_update");
        _checkUpdateButton.MinHeight = 32;
        _checkUpdateButton.MinWidth = 104;
        _checkUpdateButton.HorizontalAlignment = HorizontalAlignment.Right;
        _checkUpdateButton.ToolTip = Localization.T("check_update_tooltip");
        _checkUpdateButton.Click += async (_, _) => await CheckForUpdatesAsync(manual: true);
        Grid.SetColumn(_checkUpdateButton, 6);
        row.Children.Add(_checkUpdateButton);
        panel.Children.Add(row);

        panel.Children.Add(new TextBlock
        {
            Text = Localization.T("auto_update_hint"),
            Foreground = UiTheme.SecondaryText,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        });
        return CreateSectionBorder(panel);
    }

    private Grid BuildBottomBar()
    {
        _footerText.FontSize = 11;
        _footerText.TextWrapping = TextWrapping.Wrap;
        _footerText.VerticalAlignment = VerticalAlignment.Center;
        _footerText.Margin = new Thickness(2, 0, 12, 0);
        Grid.SetColumn(_footerText, 0);

        var saveButton = new Button
        {
            Content = Localization.T("save_settings"),
            MinHeight = 34,
            MinWidth = 112,
            HorizontalAlignment = HorizontalAlignment.Right,
            Appearance = ControlAppearance.Primary
        };
        saveButton.Click += (_, _) => SaveChanges();
        Grid.SetColumn(saveButton, 1);

        var bar = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.Children.Add(_footerText);
        bar.Children.Add(saveButton);
        ResetFooterText();
        return bar;
    }

    private Border BuildServiceSection(
        string titleKey,
        string descriptionKey,
        ServiceWidgets widgets,
        string defaultPath)
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle(titleKey));
        panel.Children.Add(new TextBlock
        {
            Text = Localization.T(descriptionKey),
            Foreground = UiTheme.SecondaryText,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });

        var row = new Grid();
        AddServiceColumns(row);

        var ipLabel = FieldLabel("bind_ip");
        Grid.SetColumn(ipLabel, 0);
        row.Children.Add(ipLabel);

        widgets.IpCombo.MinHeight = 32;
        widgets.IpCombo.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(widgets.IpCombo, 1);
        row.Children.Add(widgets.IpCombo);

        var portLabel = FieldLabel("bind_port");
        Grid.SetColumn(portLabel, 3);
        row.Children.Add(portLabel);

        UiTheme.ConfigureNumberBox(widgets.PortBox, 1, 65535, 1);
        widgets.PortBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(widgets.PortBox, 4);
        row.Children.Add(widgets.PortBox);

        widgets.ToggleButton.MinHeight = 32;
        widgets.ToggleButton.MinWidth = 104;
        widgets.ToggleButton.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(widgets.ToggleButton, 6);
        row.Children.Add(widgets.ToggleButton);
        panel.Children.Add(row);

        var keyRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        AddServiceColumns(keyRow);

        var keyLabel = FieldLabel("api_key");
        Grid.SetColumn(keyLabel, 0);
        keyRow.Children.Add(keyLabel);

        widgets.KeyBox.MinHeight = 32;
        widgets.KeyBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        widgets.KeyBox.VerticalContentAlignment = VerticalAlignment.Center;
        widgets.KeyBox.FontFamily = new System.Windows.Media.FontFamily("Consolas");
        widgets.KeyBox.FontSize = 12;
        widgets.KeyBox.Padding = new Thickness(10, 0, 10, 0);
        widgets.KeyBox.ToolTip = Localization.T("api_key_tooltip");
        widgets.KeyBox.IsReadOnlyCaretVisible = true;
        Grid.SetColumn(widgets.KeyBox, 1);
        Grid.SetColumnSpan(widgets.KeyBox, 4);
        keyRow.Children.Add(widgets.KeyBox);

        widgets.GenerateKeyButton.Content = Localization.T("api_key_generate");
        widgets.GenerateKeyButton.MinHeight = 32;
        widgets.GenerateKeyButton.MinWidth = 104;
        widgets.GenerateKeyButton.HorizontalAlignment = HorizontalAlignment.Left;
        widgets.GenerateKeyButton.ToolTip = Localization.T("api_key_tooltip");
        Grid.SetColumn(widgets.GenerateKeyButton, 6);
        keyRow.Children.Add(widgets.GenerateKeyButton);
        panel.Children.Add(keyRow);

        var footer = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        AddServiceColumns(footer);

        widgets.EndpointText.Foreground = UiTheme.SecondaryText;
        widgets.EndpointText.FontSize = 11;
        widgets.EndpointText.TextWrapping = TextWrapping.Wrap;
        widgets.EndpointText.VerticalAlignment = VerticalAlignment.Center;
        widgets.EndpointText.Background = System.Windows.Media.Brushes.Transparent;
        widgets.EndpointText.Cursor = System.Windows.Input.Cursors.Hand;
        widgets.EndpointText.ToolTip = Localization.T("copy_endpoint_tooltip");
        widgets.EndpointText.MouseEnter += (_, _) => widgets.EndpointText.TextDecorations = TextDecorations.Underline;
        widgets.EndpointText.MouseLeave += (_, _) => widgets.EndpointText.TextDecorations = null;
        widgets.EndpointText.MouseLeftButtonUp += (_, _) => CopyEndpoint(widgets, defaultPath);
        Grid.SetColumn(widgets.EndpointText, 0);
        Grid.SetColumnSpan(widgets.EndpointText, 6);
        footer.Children.Add(widgets.EndpointText);

        widgets.CopyConfigButton.Content = Localization.T("copy_config");
        widgets.CopyConfigButton.MinHeight = 30;
        widgets.CopyConfigButton.MinWidth = 120;
        widgets.CopyConfigButton.HorizontalAlignment = HorizontalAlignment.Left;
        widgets.CopyConfigButton.VerticalAlignment = VerticalAlignment.Center;
        widgets.CopyConfigButton.ToolTip = Localization.T("copy_config_tooltip");
        Grid.SetColumn(widgets.CopyConfigButton, 6);
        footer.Children.Add(widgets.CopyConfigButton);
        panel.Children.Add(footer);

        widgets.StatusText.FontSize = 12;
        widgets.StatusText.Margin = new Thickness(0, 6, 0, 0);
        widgets.StatusText.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(widgets.StatusText);

        widgets.CopyFeedbackTimer.Tick += (_, _) =>
        {
            widgets.CopyFeedbackTimer.Stop();
            UpdateServiceUi(widgets, defaultPath);
        };
        widgets.IpCombo.SelectionChanged += (_, _) => OnEndpointChanged(widgets, defaultPath);
        widgets.PortBox.ValueChanged += (_, _) => OnEndpointChanged(widgets, defaultPath);
        widgets.KeyBox.TextChanged += (_, _) => OnApiKeyChanged(widgets, defaultPath);
        widgets.GenerateKeyButton.Click += (_, _) => GenerateApiKey(widgets);
        widgets.CopyConfigButton.Click += (_, _) => CopyServiceConfig(widgets, defaultPath);
        widgets.ToggleButton.Click += (_, _) => ToggleService(widgets, defaultPath);
        return CreateSectionBorder(panel);
    }

    private static void AddServiceColumns(Grid grid)
    {
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        // Explicit spacer keeps the port box and the action button visually separated.
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    private static Border CreateSectionBorder(UIElement child) => new()
    {
        Background = UiTheme.Surface,
        BorderBrush = UiTheme.Separator,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(16, 14, 16, 16),
        Margin = new Thickness(0, 0, 0, 14),
        Child = child
    };

    private static TextBlock SectionTitle(string key) => new()
    {
        Text = Localization.T(key),
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Foreground = UiTheme.Text,
        Margin = new Thickness(0, 0, 0, 8)
    };

    private static TextBlock FieldLabel(string key) => new()
    {
        Text = Localization.T(key),
        Foreground = UiTheme.SecondaryText,
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void LoadSettingsIntoUi()
    {
        _loading = true;
        try
        {
            _proxyBox.Text = _settings.DownloadProxy;
            RefreshModelAvailability();
            SelectOption(_modelCombo, OcrEngineService.NormalizeOcrModelSize(_settings.OcrModelSize));
            _cacheBox.Value = OcrEngineService.NormalizeOcrModelCacheMinutes(_settings.OcrModelCacheMinutes);
            _startWithSystemToggle.IsChecked = _settings.StartWithSystem;
            _autoStartServicesToggle.IsChecked = _settings.AutoStartServices;
            _autoUpdateToggle.IsChecked = _settings.AutoUpdate;
            LoadServiceWidget(_openAi, "/v1/chat/completions");
            LoadServiceWidget(_mcp, "/mcp");
        }
        finally
        {
            _loading = false;
        }
        UpdateServiceUi(_openAi, "/v1/chat/completions");
        UpdateServiceUi(_mcp, "/mcp");
        _footerResetTimer.Stop();
        ResetFooterText();
    }

    private void LoadServiceWidget(ServiceWidgets widgets, string defaultPath)
    {
        widgets.IpCombo.Items.Clear();
        foreach (var option in BindAddressService.GetOptions(widgets.Settings.BindAddress))
        {
            widgets.IpCombo.Items.Add(new OptionItem { Value = option.Value, Text = option.Display });
        }
        SelectOption(widgets.IpCombo, widgets.Settings.BindAddress);
        widgets.PortBox.Value = Math.Clamp(widgets.Settings.Port, 1, 65535);
        if (string.IsNullOrWhiteSpace(widgets.Settings.ApiKey))
            widgets.Settings.ApiKey = ApiKeyGenerator.Generate();
        widgets.KeyBox.Text = widgets.Settings.ApiKey;
        UpdateServiceUi(widgets, defaultPath);
    }

    private static void SelectOption(ComboBox combo, string value)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is OptionItem item &&
                string.Equals(item.Value, value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        if (combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    private static string SelectedValue(ComboBox combo) =>
        (combo.SelectedItem as OptionItem)?.Value ?? BindAddressService.LoopbackIPv4;

    private string ServiceEndpoint(ServiceWidgets widgets, string defaultPath)
    {
        string ip = widgets.Service.IsRunning && widgets.Service.BoundAddress != null
            ? widgets.Service.BoundAddress.ToString()
            : SelectedValue(widgets.IpCombo);
        int port = widgets.Service.IsRunning && widgets.Service.BoundPort > 0
            ? widgets.Service.BoundPort
            : Math.Clamp(UiTheme.NumberInt(widgets.PortBox, widgets.Settings.Port), 1, 65535);
        return BindAddressService.BuildEndpoint(ip, port, defaultPath);
    }

    private void UpdateServiceUi(ServiceWidgets widgets, string defaultPath)
    {
        widgets.CopyFeedbackTimer.Stop();
        bool running = widgets.Service.IsRunning;
        widgets.IpCombo.IsEnabled = !running;
        widgets.PortBox.IsEnabled = !running;
        widgets.KeyBox.IsReadOnly = running;
        widgets.GenerateKeyButton.IsEnabled = !running;
        widgets.ToggleButton.Content = Localization.T(running ? "service_stop" : "service_start");
        widgets.EndpointText.Text = Localization.Format(
            widgets.Service.Kind == OcrServiceKind.OpenAi ? "endpoint_openai" : "endpoint_mcp",
            ServiceEndpoint(widgets, defaultPath));
        if (running)
        {
            widgets.StatusText.Foreground = UiTheme.Success;
            widgets.StatusText.Text = Localization.Format("service_running",
                ServiceEndpoint(widgets, defaultPath));
        }
        else
        {
            widgets.StatusText.Foreground = UiTheme.SecondaryText;
            widgets.StatusText.Text = Localization.T("service_stopped");
        }

        bool anyRunning = HasRunningService;
        if (anyRunning != _reportedRunningState)
        {
            _reportedRunningState = anyRunning;
            ServiceStateChanged?.Invoke(anyRunning);
        }
    }

    private void CopyEndpoint(ServiceWidgets widgets, string defaultPath)
    {
        CopyText(widgets, ServiceEndpoint(widgets, defaultPath), "copied_endpoint");
    }

    private void CopyServiceConfig(ServiceWidgets widgets, string defaultPath)
    {
        string endpoint = ServiceEndpoint(widgets, defaultPath);
        string apiKey = widgets.KeyBox.Text.Trim();
        if (apiKey.Length == 0)
            apiKey = widgets.Settings.ApiKey;
        string config = widgets.Service.Kind == OcrServiceKind.OpenAi
            ? ServiceConfigText.OpenAi(endpoint, apiKey)
            : ServiceConfigText.Mcp(endpoint, apiKey);
        CopyText(widgets, config, "copied_config");
    }

    private void CopyText(ServiceWidgets widgets, string text, string feedbackKey)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                System.Windows.Clipboard.SetText(text);
                widgets.CopyFeedbackTimer.Stop();
                widgets.StatusText.Foreground = UiTheme.Success;
                widgets.StatusText.Text = Localization.T(feedbackKey);
                widgets.CopyFeedbackTimer.Start();
                return;
            }
            catch (Exception ex) when (attempt < 3)
            {
                AppLog.Warn("clipboard copy retry: " + ex.Message);
                Thread.Sleep(30);
            }
            catch (Exception ex)
            {
                AppLog.Warn("failed to copy to clipboard: " + ex.Message);
                widgets.CopyFeedbackTimer.Stop();
                widgets.StatusText.Foreground = UiTheme.Error;
                widgets.StatusText.Text = Localization.T("copy_failed");
                return;
            }
        }
    }

    private void OnOcrModelChanged()
    {
        if (_loading)
            return;
        string? value = (_modelCombo.SelectedItem as OptionItem)?.Value;
        if (value == null)
            return;
        _settings.OcrModelSize = OcrEngineService.NormalizeOcrModelSize(value);
        RefreshModelAvailability();
    }

    /// <summary>Updates download button state, combo labels and availability hints.</summary>
    private void RefreshModelAvailability()
    {
        if (_refreshingModelAvailability)
            return;
        _refreshingModelAvailability = true;
        try
        {
            RefreshModelAvailabilityCore();
        }
        finally
        {
            _refreshingModelAvailability = false;
        }
    }

    private void RefreshModelAvailabilityCore()
    {
        foreach (var (profileId, button) in _downloadButtons)
        {
            UpdateDownloadButton(button, profileId,
                Localization.T("model_download_" + profileId),
                ModelCatalog.IsInstalled(profileId));
        }

        foreach (var item in _modelCombo.Items)
        {
            if (item is OptionItem option)
            {
                bool installed = ModelCatalog.IsInstalled(option.Value);
                string label = Localization.T("ocr_model_" + option.Value);
                option.Text = installed
                    ? $"{label} · {Localization.T("model_installed")}"
                    : $"{label} · {Localization.T("model_not_installed")}";
            }
        }
        // Force the ComboBox to repaint the updated ToString() labels.
        _modelCombo.Items.Refresh();

        string selectedId = ModelCatalog.Normalize(_settings.OcrModelSize);
        if (_modelDownloadInProgress)
            return;
        if (!ModelCatalog.IsInstalled(selectedId))
        {
            _downloadStatusText.Foreground = UiTheme.Error;
            _downloadStatusText.Text = Localization.Format("model_profile_missing_fallback", selectedId);
        }
        else
        {
            _downloadStatusText.Foreground = UiTheme.SecondaryText;
            _downloadStatusText.Text = string.Empty;
        }
    }

    private void UpdateDownloadButton(Button button, string profileId, string downloadLabel, bool installed)
    {
        button.Content = installed
            ? $"{profileId} · {Localization.T("model_installed")}"
            : downloadLabel;
        button.IsEnabled = !installed && !_modelDownloadInProgress;
    }

    private async void StartModelDownload(string profileId)
    {
        if (_modelDownloadInProgress)
            return;
        string proxy;
        try
        {
            proxy = ProxyHttpClientFactory.ResolveProxy(_settings.DownloadProxy);
        }
        catch (Exception ex)
        {
            ShowFooterFeedback(ex.Message, UiTheme.Error, autoReset: false);
            return;
        }

        _downloadCts = new CancellationTokenSource();
        _modelDownloadInProgress = true;
        UpdateModelDownloadButtons();
        _downloadProgress.Visibility = Visibility.Visible;
        _downloadProgress.Value = 0;
        _downloadStatusText.Foreground = UiTheme.SecondaryText;
        try
        {
            var progress = new Progress<ModelDownloadProgress>(OnModelDownloadProgress);
            await ModelDownloadService.DownloadAsync(profileId, proxy, progress, _downloadCts.Token)
                .ConfigureAwait(true);
            ShowFooterFeedback(Localization.Format("model_download_done", profileId), UiTheme.Success);
        }
        catch (OperationCanceledException)
        {
            _downloadStatusText.Foreground = UiTheme.SecondaryText;
            _downloadStatusText.Text = Localization.Format("model_download_cancelled", profileId);
            ShowFooterFeedback(Localization.Format("model_download_cancelled", profileId), UiTheme.SecondaryText);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"failed to download {profileId} model: " + ex.Message);
            _downloadStatusText.Foreground = UiTheme.Error;
            _downloadStatusText.Text = Localization.Format("model_download_failed", profileId, ex.Message);
            ShowFooterFeedback(Localization.Format("model_download_failed", profileId, ex.Message),
                UiTheme.Error, autoReset: false);
        }
        finally
        {
            _downloadCts?.Dispose();
            _downloadCts = null;
            _modelDownloadInProgress = false;
            _downloadProgress.Visibility = Visibility.Collapsed;
            _cancelDownloadButton.IsEnabled = false;
            RefreshModelAvailability();
        }
    }

    private void OnModelDownloadProgress(ModelDownloadProgress state)
    {
        if (!_modelDownloadInProgress)
            return;
        _downloadProgress.Value = Math.Clamp(state.Fraction * 100d, 0d, 100d);
        _downloadStatusText.Foreground = UiTheme.SecondaryText;
        _downloadStatusText.Text = state.Message;
    }

    private void UpdateModelDownloadButtons()
    {
        foreach (Button button in _downloadButtons.Values)
            button.IsEnabled = false;
        _cancelDownloadButton.IsEnabled = true;
    }

    private void OnOcrCacheChanged()
    {
        if (_loading)
            return;
        _settings.OcrModelCacheMinutes = OcrEngineService.NormalizeOcrModelCacheMinutes(
            UiTheme.NumberInt(_cacheBox, _settings.OcrModelCacheMinutes));
    }

    private void OnGeneralOptionChanged()
    {
        if (_loading)
            return;
        _settings.StartWithSystem = _startWithSystemToggle.IsChecked == true;
        _settings.AutoStartServices = _autoStartServicesToggle.IsChecked == true;
        _settings.AutoUpdate = _autoUpdateToggle.IsChecked == true;
    }

    private void OnEndpointChanged(ServiceWidgets widgets, string defaultPath)
    {
        if (_loading)
            return;
        if (!widgets.Service.IsRunning)
        {
            widgets.Settings.BindAddress = SelectedValue(widgets.IpCombo);
            widgets.Settings.Port = Math.Clamp(
                UiTheme.NumberInt(widgets.PortBox, widgets.Settings.Port), 1, 65535);
        }
        UpdateServiceUi(widgets, defaultPath);
    }

    private void OnApiKeyChanged(ServiceWidgets widgets, string defaultPath)
    {
        if (_loading)
            return;
        string key = widgets.KeyBox.Text.Trim();
        if (key.Length == 0)
            return;
        if (!string.Equals(widgets.Settings.ApiKey, key, StringComparison.Ordinal))
            widgets.Settings.ApiKey = key;
        if (!widgets.Service.IsRunning)
            UpdateServiceUi(widgets, defaultPath);
    }

    private void GenerateApiKey(ServiceWidgets widgets)
    {
        if (widgets.Service.IsRunning)
            return;
        string current = widgets.KeyBox.Text.Trim();
        string key;
        do
        {
            key = ApiKeyGenerator.Generate();
        } while (string.Equals(key, current, StringComparison.Ordinal));
        widgets.KeyBox.Text = key;
        widgets.KeyBox.CaretIndex = key.Length;
    }

    private void ToggleService(ServiceWidgets widgets, string defaultPath)
    {
        if (widgets.Service.IsRunning)
        {
            widgets.Service.Stop();
            UpdateServiceUi(widgets, defaultPath);
            return;
        }

        string apiKey = widgets.KeyBox.Text.Trim();
        if (apiKey.Length == 0)
        {
            widgets.StatusText.Foreground = UiTheme.Error;
            widgets.StatusText.Text = Localization.T("api_key_required");
            widgets.KeyBox.Focus();
            return;
        }
        if (!string.Equals(widgets.KeyBox.Text, apiKey, StringComparison.Ordinal))
            widgets.KeyBox.Text = apiKey;

        string ip = SelectedValue(widgets.IpCombo);
        int port = Math.Clamp(UiTheme.NumberInt(widgets.PortBox, widgets.Settings.Port), 1, 65535);
        widgets.Settings.BindAddress = ip;
        widgets.Settings.Port = port;
        widgets.Settings.ApiKey = apiKey;
        try
        {
            widgets.Service.Start(ip, port, apiKey);
            UpdateServiceUi(widgets, defaultPath);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"failed to start {widgets.Service.ServiceName} service on {ip}:{port}: {ex.Message}");
            UpdateServiceUi(widgets, defaultPath);
            widgets.StatusText.Foreground = UiTheme.Error;
            widgets.StatusText.Text = Localization.Format("service_conflict", ex.Message);
        }
    }

    private static void CopySettings(AppSettings source, AppSettings target)
    {
        target.OcrModelSize = source.OcrModelSize;
        target.OcrModelCacheMinutes = source.OcrModelCacheMinutes;
        target.StartWithSystem = source.StartWithSystem;
        target.AutoStartServices = source.AutoStartServices;
        target.AutoUpdate = source.AutoUpdate;
        target.DownloadProxy = source.DownloadProxy;
        CopyEndpoint(source.OpenAi, target.OpenAi);
        CopyEndpoint(source.Mcp, target.Mcp);
    }

    private static void CopyEndpoint(ServiceEndpointSettings source, ServiceEndpointSettings target)
    {
        target.BindAddress = source.BindAddress;
        target.Port = source.Port;
        target.ApiKey = source.ApiKey;
    }

    private void ResetFooterText()
    {
        _footerText.Foreground = UiTheme.SecondaryText;
        _footerText.Text = Localization.Format("settings_saved", SettingsStore.FilePath);
    }

    private void ShowFooterFeedback(string text, System.Windows.Media.Brush color, bool autoReset = true)
    {
        _footerResetTimer.Stop();
        _footerText.Foreground = color;
        _footerText.Text = text;
        if (autoReset)
            _footerResetTimer.Start();
    }

    private void SaveChanges()
    {
        bool autoUpdateWasSaved = _savedSettings.AutoUpdate;
        try
        {
            // Validate the proxy before persisting so a typo does not break future downloads.
            ProxyHttpClientFactory.ResolveProxy(_settings.DownloadProxy);
            SettingsStore.Save(_settings);
            CopySettings(_settings, _savedSettings);
            OcrEngineService.ApplySettings(_settings);

            // Restore auto-generated keys if a key box was cleared before saving.
            if (string.IsNullOrWhiteSpace(_openAi.KeyBox.Text.Trim()))
                _openAi.KeyBox.Text = _settings.OpenAi.ApiKey;
            if (string.IsNullOrWhiteSpace(_mcp.KeyBox.Text.Trim()))
                _mcp.KeyBox.Text = _settings.Mcp.ApiKey;

            string? startupError = null;
            try
            {
                StartupService.Apply(_settings.StartWithSystem);
            }
            catch (Exception ex)
            {
                AppLog.Warn("failed to apply startup registration: " + ex.Message);
                startupError = ex.Message;
            }

            if (!_settings.AutoUpdate)
                _autoUpdateTimer.Stop();
            else if (!autoUpdateWasSaved)
                ScheduleAutoUpdate(TimeSpan.FromSeconds(5));

            if (startupError == null)
                ShowFooterFeedback(Localization.T("settings_save_ok"), UiTheme.Success);
            else
                ShowFooterFeedback(Localization.Format("startup_apply_failed", startupError), UiTheme.Error, autoReset: false);
        }
        catch (Exception ex)
        {
            AppLog.Warn("failed to save settings: " + ex.Message);
            ShowFooterFeedback(Localization.Format("settings_save_failed", ex.Message), UiTheme.Error, autoReset: false);
        }
    }

    private void AutoStartServicesOnLaunch()
    {
        if (!_settings.AutoStartServices)
            return;
        if (!_openAi.Service.IsRunning)
            ToggleService(_openAi, "/v1/chat/completions");
        if (!_mcp.Service.IsRunning)
            ToggleService(_mcp, "/mcp");
    }

    private void ScheduleAutoUpdate(TimeSpan delay)
    {
        _autoUpdateTimer.Stop();
        if (!_settings.AutoUpdate)
            return;
        _autoUpdateTimer.Interval = delay;
        _autoUpdateTimer.Start();
    }

    private async void OnAutoUpdateTimerTick(object? sender, EventArgs e)
    {
        _autoUpdateTimer.Stop();
        if (_settings.AutoUpdate)
            await CheckForUpdatesAsync(manual: false);
        if (_settings.AutoUpdate)
        {
            _autoUpdateTimer.Interval = TimeSpan.FromHours(24);
            _autoUpdateTimer.Start();
        }
    }

    private MessageBoxResult ShowMessage(string message, MessageBoxButton button, MessageBoxImage image) =>
        IsVisible
            ? MessageBox.Show(this, message, Title, button, image)
            : MessageBox.Show(message, Title, button, image);

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_updateCheckInProgress)
        {
            if (manual)
                ShowMessage(Localization.T("update_in_progress"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _updateCheckInProgress = true;
        _checkUpdateButton.IsEnabled = false;
        _checkUpdateButton.Content = Localization.T("checking_update");
        if (manual)
            ShowFooterFeedback(Localization.T("update_checking"), UiTheme.SecondaryText, autoReset: false);
        try
        {
            UpdateInfo? update;
            try
            {
                update = await UpdateService.CheckForUpdateAsync(downloadProxy: _settings.DownloadProxy);
            }
            catch (Exception ex)
            {
                AppLog.Warn("update check failed: " + ex.Message);
                if (manual)
                {
                    ResetFooterText();
                    ShowMessage(Localization.Format("update_check_failed", ex.Message),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return;
            }

            if (update == null)
            {
                if (manual)
                {
                    ResetFooterText();
                    ShowMessage(Localization.Format("update_latest", UpdateService.CurrentVersion.ToString(3)),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return;
            }

            MessageBoxResult answer = ShowMessage(
                Localization.Format("update_available", update.Version.ToString(3), UpdateService.CurrentVersion.ToString(3)),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                if (manual)
                    ResetFooterText();
                return;
            }

            _checkUpdateButton.Content = Localization.T("downloading_update");
            string staging;
            try
            {
                var progress = new Progress<double>(value =>
                {
                    _footerResetTimer.Stop();
                    _footerText.Foreground = UiTheme.SecondaryText;
                    _footerText.Text = Localization.Format("update_download_progress",
                        (int)Math.Round(value * 100));
                });
                staging = await UpdateService.DownloadUpdateAsync(
                    update, progress, downloadProxy: _settings.DownloadProxy);
            }
            catch (Exception ex)
            {
                AppLog.Warn("update download failed: " + ex.Message);
                ResetFooterText();
                ShowMessage(Localization.Format("update_download_failed", ex.Message),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            MessageBoxResult ready = ShowMessage(
                Localization.Format("update_ready", update.Version.ToString(3)),
                MessageBoxButton.OKCancel,
                MessageBoxImage.Information);
            if (ready != MessageBoxResult.OK)
            {
                UpdateService.DiscardDownload(staging);
                ResetFooterText();
                return;
            }

            try
            {
                UpdateService.LaunchInstaller(staging, AppContext.BaseDirectory);
            }
            catch (Exception ex)
            {
                AppLog.Warn("failed to launch updater: " + ex.Message);
                UpdateService.DiscardDownload(staging);
                ResetFooterText();
                ShowMessage(Localization.Format("update_install_failed", ex.Message),
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            AppLog.Info("update installer launched; restarting for version " + update.Version.ToString(3));
            StopServicesForExit();
            System.Windows.Application.Current.Shutdown();
        }
        finally
        {
            _updateCheckInProgress = false;
            _checkUpdateButton.IsEnabled = true;
            _checkUpdateButton.Content = Localization.T("check_update");
        }
    }

    public void ShowSettings()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    public bool ConfirmAndPrepareExit()
    {
        if (HasRunningService)
        {
            MessageBoxResult result = IsVisible
                ? MessageBox.Show(
                    this,
                    Localization.T("close_confirm"),
                    Title,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question)
                : MessageBox.Show(
                    Localization.T("close_confirm"),
                    Title,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes)
                return false;
        }
        StopServicesForExit();
        return true;
    }

    public void StopServicesForExit()
    {
        _allowClose = true;
        _openAi.Service.Stop();
        _mcp.Service.Stop();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            // Closing the settings window only hides it; the tray icon keeps the app alive.
            e.Cancel = true;
            Hide();
            AppLog.Info("settings window hidden to tray");
            return;
        }
        base.OnClosing(e);
    }
}
