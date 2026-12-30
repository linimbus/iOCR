// iOCR - shared dark theme brushes and control helpers.
using System.Windows;
using System.Windows.Media;
using iOCR.App;
using Color = System.Windows.Media.Color;
using NumberBox = Wpf.Ui.Controls.NumberBox;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace iOCR.UI;

internal static class UiTheme
{
    internal static readonly SolidColorBrush WindowBackground = new(Color.FromRgb(0x20, 0x20, 0x20));
    internal static readonly SolidColorBrush Surface = new(Color.FromRgb(0x27, 0x27, 0x27));
    internal static readonly SolidColorBrush Separator = new(Color.FromRgb(0x3A, 0x3A, 0x3A));
    internal static readonly SolidColorBrush Text = new(Color.FromRgb(0xF0, 0xF0, 0xF0));
    internal static readonly SolidColorBrush SecondaryText = new(Color.FromRgb(0xA8, 0xA8, 0xA8));
    internal static readonly SolidColorBrush Accent = new(Color.FromRgb(0x3B, 0x82, 0xF6));
    internal static readonly SolidColorBrush Success = new(Color.FromRgb(0x4C, 0xC2, 0x6E));
    internal static readonly SolidColorBrush Error = new(Color.FromRgb(0xFF, 0x6B, 0x6B));

    internal static void ConfigureNumberBox(
        NumberBox box,
        double minimum,
        double maximum,
        double smallChange = 1,
        double? width = null)
    {
        box.Minimum = minimum;
        box.Maximum = maximum;
        box.SmallChange = smallChange;
        box.LargeChange = Math.Max(smallChange, (maximum - minimum) / 10d);
        box.MaxDecimalPlaces = 0;
        box.AcceptsExpression = false;
        box.SpinButtonPlacementMode = Wpf.Ui.Controls.NumberBoxSpinButtonPlacementMode.Compact;
        box.VerticalAlignment = VerticalAlignment.Center;
        if (width.HasValue)
            box.Width = width.Value;
    }

    internal static int NumberInt(NumberBox box, int fallback = 0)
    {
        double value = box.Value.HasValue && !double.IsNaN(box.Value.Value) ? box.Value.Value : fallback;
        return (int)Math.Round(value);
    }
}
