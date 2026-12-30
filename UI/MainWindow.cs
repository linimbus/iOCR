// iOCR - settings and service control window.
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using iOCR.App;
using iOCR.Services;
using Button = Wpf.Ui.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Localization = iOCR.App.Localization;
using MessageBox = System.Windows.MessageBox;
using NumberBox = Wpf.Ui.Controls.NumberBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBlock = Wpf.Ui.Controls.TextBlock;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace iOCR.UI;

/// <summary>Main window: configure OCR model and start/stop the OpenAI-compatible and MCP HTTP services.</summary>
public sealed class MainWindow : Window
{
    private sealed class OptionItem
    {
        public string Value { get; init; } = string.Empty;
        public string Text { get; init; } = string.Empty;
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
        public Button ToggleButton { get; } = new();
        public TextBlock StatusText { get; } = new();
        public TextBlock EndpointText { get; } = new();
    }

    private readonly AppSettings _settings;
    private readonly ComboBox _modelCombo = new();
    private readonly NumberBox _cacheBox = new();
    private readonly ServiceWidgets _openAi;
    private readonly ServiceWidgets _mcp;
    private bool _loading;

    public MainWindow(AppSettings settings)
    {
        _settings = settings;
        _openAi = new ServiceWidgets(new OcrHttpService(OcrServiceKind.OpenAi), settings.OpenAi);
        _mcp = new ServiceWidgets(new OcrHttpService(OcrServiceKind.Mcp), settings.Mcp);

        Title = Localization.T("app_title");
        Width = 760;
        Height = 650;
        MinWidth = 720;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UiTheme.WindowBackground;
        Foreground = UiTheme.Text;
        FontFamily = AppFonts.UiFamily;
        FontSize = 13;
        UseLayoutRounding = true;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        BuildUi();
        LoadSettingsIntoUi();
        Closing += OnClosing;
    }

    private void BuildUi()
    {
        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 20) };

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

        root.Children.Add(new TextBlock
        {
            Text = Localization.Format("settings_saved", SettingsStore.FilePath),
            Foreground = UiTheme.SecondaryText,
            FontSize = 11,
            Margin = new Thickness(2, 2, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });

        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root
        };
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
        _modelCombo.Items.Add(new OptionItem
        {
            Value = OcrEngineService.OcrModelSmall,
            Text = Localization.T("ocr_model_small")
        });
        _modelCombo.Items.Add(new OptionItem
        {
            Value = OcrEngineService.OcrModelMobile,
            Text = Localization.T("ocr_model_mobile")
        });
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

        _modelCombo.SelectionChanged += (_, _) => OnOcrModelChanged();
        _cacheBox.ValueChanged += (_, _) => OnOcrCacheChanged();
        return CreateSectionBorder(panel);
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
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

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
        Grid.SetColumn(widgets.ToggleButton, 5);
        row.Children.Add(widgets.ToggleButton);
        panel.Children.Add(row);

        widgets.EndpointText.Foreground = UiTheme.SecondaryText;
        widgets.EndpointText.FontSize = 11;
        widgets.EndpointText.Margin = new Thickness(0, 8, 0, 0);
        widgets.EndpointText.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(widgets.EndpointText);

        widgets.StatusText.FontSize = 12;
        widgets.StatusText.Margin = new Thickness(0, 6, 0, 0);
        widgets.StatusText.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(widgets.StatusText);

        widgets.IpCombo.SelectionChanged += (_, _) => OnEndpointChanged(widgets, defaultPath);
        widgets.PortBox.ValueChanged += (_, _) => OnEndpointChanged(widgets, defaultPath);
        widgets.ToggleButton.Click += (_, _) => ToggleService(widgets, defaultPath);
        return CreateSectionBorder(panel);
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
            SelectOption(_modelCombo, OcrEngineService.NormalizeOcrModelSize(_settings.OcrModelSize));
            _cacheBox.Value = OcrEngineService.NormalizeOcrModelCacheMinutes(_settings.OcrModelCacheMinutes);
            LoadServiceWidget(_openAi, "/v1/chat/completions");
            LoadServiceWidget(_mcp, "/mcp");
        }
        finally
        {
            _loading = false;
        }
        UpdateServiceUi(_openAi, "/v1/chat/completions");
        UpdateServiceUi(_mcp, "/mcp");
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
        bool running = widgets.Service.IsRunning;
        widgets.IpCombo.IsEnabled = !running;
        widgets.PortBox.IsEnabled = !running;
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
    }

    private void OnOcrModelChanged()
    {
        if (_loading)
            return;
        string? value = ( _modelCombo.SelectedItem as OptionItem)?.Value;
        if (value == null)
            return;
        _settings.OcrModelSize = OcrEngineService.NormalizeOcrModelSize(value);
        SaveSettings();
    }

    private void OnOcrCacheChanged()
    {
        if (_loading)
            return;
        _settings.OcrModelCacheMinutes = OcrEngineService.NormalizeOcrModelCacheMinutes(
            UiTheme.NumberInt(_cacheBox, _settings.OcrModelCacheMinutes));
        SaveSettings();
        OcrEngineService.ApplySettings(_settings);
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
            SaveSettings();
        }
        UpdateServiceUi(widgets, defaultPath);
    }

    private void ToggleService(ServiceWidgets widgets, string defaultPath)
    {
        if (widgets.Service.IsRunning)
        {
            widgets.Service.Stop();
            UpdateServiceUi(widgets, defaultPath);
            return;
        }

        string ip = SelectedValue(widgets.IpCombo);
        int port = Math.Clamp(UiTheme.NumberInt(widgets.PortBox, widgets.Settings.Port), 1, 65535);
        widgets.Settings.BindAddress = ip;
        widgets.Settings.Port = port;
        SaveSettings();
        try
        {
            widgets.Service.Start(ip, port);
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

    private void SaveSettings()
    {
        try
        {
            SettingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            AppLog.Warn("failed to save settings: " + ex.Message);
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_openAi.Service.IsRunning || _mcp.Service.IsRunning)
        {
            var result = MessageBox.Show(
                this,
                Localization.T("close_confirm"),
                Title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }
        _openAi.Service.Stop();
        _mcp.Service.Stop();
    }
}
