// iOCR - local OCR service host (OpenAI-compatible HTTP API + MCP HTTP server).
using iOCR.App;
using iOCR.UI;
using Wpf.Ui.Markup;

namespace iOCR;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        AppLog.Info("iOCR starting");

        using var mutex = new Mutex(true, "iOCR.SingleInstance.v1", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                Localization.T("already_running"),
                Localization.T("app_title"),
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        var settings = SettingsStore.Load();
        OcrEngineService.ApplySettings(settings);

        var app = new System.Windows.Application
        {
            ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose
        };
        app.Resources.MergedDictionaries.Add(new ThemesDictionary
        {
            Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark
        });
        app.Resources.MergedDictionaries.Add(new ControlsDictionary());
        app.DispatcherUnhandledException += (_, e) =>
        {
            AppLog.Error("unhandled UI exception: " + e.Exception);
            System.Windows.MessageBox.Show(
                Localization.Format("unexpected_error", e.Exception.Message),
                Localization.T("app_title"),
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            e.Handled = true;
        };

        var window = new MainWindow(settings);
        app.MainWindow = window;
        app.Run(window);
        AppLog.Info("iOCR stopped");
    }
}
