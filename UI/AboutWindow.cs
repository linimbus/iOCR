// iOCR - About dialog opened from the tray menu.
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iOCR.App;
using Button = Wpf.Ui.Controls.Button;
using ControlAppearance = Wpf.Ui.Controls.ControlAppearance;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Localization = iOCR.App.Localization;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBlock = Wpf.Ui.Controls.TextBlock;
using TitleBar = Wpf.Ui.Controls.TitleBar;
using VerticalAlignment = System.Windows.VerticalAlignment;
using WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType;
using WindowCornerPreference = Wpf.Ui.Controls.WindowCornerPreference;

namespace iOCR.UI;

public sealed class AboutWindow : FluentWindow
{
    public AboutWindow()
    {
        string version = typeof(AboutWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.3";
        Title = Localization.T("about_title");
        Width = 460;
        Height = 450;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowBackdropType = WindowBackdropType.None;
        WindowCornerPreference = WindowCornerPreference.Round;
        ExtendsContentIntoTitleBar = true;
        Background = UiTheme.WindowBackground;
        Foreground = UiTheme.Text;
        FontFamily = AppFonts.UiFamily;
        FontSize = 13;
        UseLayoutRounding = true;

        var titleBar = new TitleBar
        {
            Title = Title,
            Height = 42,
            Background = UiTheme.WindowBackground,
            Foreground = UiTheme.Text,
            ShowMinimize = false,
            ShowMaximize = false,
            ShowClose = true
        };

        var icon = new Image
        {
            Width = 88,
            Height = 88,
            HorizontalAlignment = HorizontalAlignment.Center,
            Source = LoadAppIcon()
        };

        var appName = new TextBlock
        {
            Text = "iOCR",
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.Text,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var versionText = new TextBlock
        {
            Text = Localization.Format("about_version", version),
            FontSize = 12,
            Foreground = UiTheme.SecondaryText,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0)
        };

        var description = new TextBlock
        {
            Text = Localization.T("about_description"),
            FontSize = 13,
            Foreground = UiTheme.Text,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = 330,
            Margin = new Thickness(0, 14, 0, 0)
        };

        var technology = new TextBlock
        {
            Text = Localization.T("subtitle"),
            FontSize = 12,
            Foreground = UiTheme.SecondaryText,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var websiteLabel = new TextBlock
        {
            Text = Localization.T("about_website"),
            FontSize = 11,
            Foreground = UiTheme.SecondaryText,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 12, 0, 0)
        };

        var websiteLink = new TextBlock
        {
            Text = UpdateService.OfficialWebsiteUrl,
            FontSize = 12,
            Foreground = UiTheme.Accent,
            HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand,
            Margin = new Thickness(0, 2, 0, 0),
            ToolTip = Localization.T("about_open_website")
        };
        websiteLink.MouseLeftButtonUp += (_, _) => OpenWebsite();

        var openWebsiteButton = new Button
        {
            Content = Localization.T("about_open_website"),
            MinWidth = 176,
            MinHeight = 34,
            Appearance = ControlAppearance.Primary
        };
        openWebsiteButton.Click += (_, _) => OpenWebsite();

        var closeButton = new Button
        {
            Content = Localization.T("about_close"),
            MinWidth = 88,
            MinHeight = 34,
            Margin = new Thickness(10, 0, 0, 0)
        };
        closeButton.Click += (_, _) => Close();

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 16, 0, 0)
        };
        buttonRow.Children.Add(openWebsiteButton);
        buttonRow.Children.Add(closeButton);

        var content = new StackPanel
        {
            Margin = new Thickness(24, 6, 24, 18),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        content.Children.Add(icon);
        content.Children.Add(appName);
        content.Children.Add(versionText);
        content.Children.Add(description);
        content.Children.Add(technology);
        content.Children.Add(websiteLabel);
        content.Children.Add(websiteLink);
        content.Children.Add(buttonRow);

        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(titleBar, 0);
        shell.Children.Add(titleBar);
        Grid.SetRow(content, 1);
        shell.Children.Add(content);
        Content = shell;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
        ContentRendered += (_, _) =>
        {
            closeButton.Focus();
            Activate();
        };
    }

    private void OpenWebsite()
    {
        try
        {
            Process.Start(new ProcessStartInfo(UpdateService.OfficialWebsiteUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("failed to open official website: " + ex.Message);
            MessageBox.Show(
                this,
                Localization.Format("about_open_website_failed", ex.Message),
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private static ImageSource? LoadAppIcon()
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri("pack://application:,,,/iOCR;component/Assets/app-256.png", UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}
