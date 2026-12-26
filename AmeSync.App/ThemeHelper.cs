using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AmeSync.App;

public static class ThemeHelper
{
    public static readonly string[] Options = ["System", "Light", "Dark"];

    static ThemeHelper() => ApplicationThemeManager.Changed += (theme, _) =>
        Application.Current.Dispatcher.BeginInvoke(() => SetColours(theme == ApplicationTheme.Dark));

    public static void Apply(string theme)
    {
        var dark = theme switch
        {
            "Light" => false,
            "Dark" => true,
            // WPF-UI 3.0.5 has no ApplySystemTheme(); map the Windows setting ourselves.
            _ => ApplicationThemeManager.GetSystemTheme() is SystemTheme.Dark or SystemTheme.HCBlack
                     or SystemTheme.Glow or SystemTheme.CapturedMotion,
        };
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light,
            StartupDiagnostics.SafeMode ? WindowBackdropType.None : WindowBackdropType.Mica);
        SetColours(dark);
    }

    /// <summary>Follows Windows only when the theme is "System".</summary>
    public static void Watch(Window window, string theme)
    {
        if (theme == "System") SystemThemeWatcher.Watch(window);
        else SystemThemeWatcher.UnWatch(window);
    }

    private static void SetColours(bool dark)
    {
        // WPF-UI writes black on every accent in dark mode, unreadable on a dark accent: choose by brightness.
        if (Application.Current.TryFindResource("AccentFillColorDefaultBrush") is SolidColorBrush { Color: var accent })
        {
            var text = Luminance(accent) > 0.18 ? Colors.Black : Colors.White;
            foreach (var key in new[] { "AccentButtonForeground", "AccentButtonForegroundPointerOver", "TextOnAccentFillColorPrimaryBrush", "CheckBoxCheckGlyphForeground" })
                Application.Current.Resources[key] = Freeze(text);
        }
        Set("Ok", dark ? "#6CCB5F" : "#0F7B0F");
        Set("Warn", dark ? "#FCB040" : "#9D5D00");
        Set("Error", dark ? "#FF99A4" : "#C42B1C");
    }

    /// <summary>WCAG relative luminance; above 0.18 black text has the better contrast.</summary>
    private static double Luminance(Color c) => 0.2126 * c.ScR + 0.7152 * c.ScG + 0.0722 * c.ScB;

    private static void Set(string name, string hex)
    {
        var colour = (Color)ColorConverter.ConvertFromString(hex);
        Application.Current.Resources[name + "Brush"] = Freeze(colour);
        colour.A = 0x24;
        Application.Current.Resources[name + "SoftBrush"] = Freeze(colour);
    }

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}
