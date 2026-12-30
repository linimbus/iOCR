// iOCR - shared application typography based on the current Windows UI font.
using System.Windows;
using FontFamily = System.Windows.Media.FontFamily;

namespace iOCR.App;

/// <summary>
/// Font helpers that keep every interface surface aligned with the Windows system
/// message/window font (for example Segoe UI on English Windows or Microsoft YaHei UI
/// on Chinese Windows).
/// </summary>
internal static class AppFonts
{
    public static FontFamily UiFamily { get; } = System.Windows.SystemFonts.MessageFontFamily;

    public static string UiFamilyName { get; } = ResolveFamilyName(UiFamily);

    private static string ResolveFamilyName(FontFamily family)
    {
        try
        {
            string source = family.Source;
            if (!string.IsNullOrWhiteSpace(source))
                return source;
        }
        catch
        {
        }
        return "Segoe UI";
    }
}
