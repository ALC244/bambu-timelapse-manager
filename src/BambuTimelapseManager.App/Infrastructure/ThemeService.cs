using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace BambuTimelapseManager.App.Infrastructure;

public static class ThemeService
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void Apply(string theme)
    {
        var light = theme == "Light";
        var colors = light
            ? new Dictionary<string, string> { ["BackgroundBrush"] = "#F0F3F1", ["CardBrush"] = "#FFFFFF", ["InsetBrush"] = "#F5F7F6",
                ["BorderBrush"] = "#DCE3DF", ["TextBrush"] = "#17271F", ["MutedBrush"] = "#596F62", ["HoverBrush"] = "#E6EDE8",
                ["AccentBrush"] = "#168755", ["AccentSoftBrush"] = "#E3F5EA", ["AccentTextBrush"] = "#FFFFFF",
                ["WarningSoftBrush"] = "#FFF0D8", ["SuccessBrush"] = "#168755", ["WarningBrush"] = "#946400", ["ErrorBrush"] = "#BE384D", ["LogBrush"] = "#F5F8F6" }
            : new Dictionary<string, string> { ["BackgroundBrush"] = "#101513", ["CardBrush"] = "#191F1C", ["InsetBrush"] = "#131A16",
                ["BorderBrush"] = "#2B3830", ["TextBrush"] = "#EAF1EC", ["MutedBrush"] = "#93A69A", ["HoverBrush"] = "#2A382F",
                ["AccentBrush"] = "#83E5AD", ["AccentSoftBrush"] = "#223E2C", ["AccentTextBrush"] = "#102217",
                ["WarningSoftBrush"] = "#402A12", ["SuccessBrush"] = "#83E5AD", ["WarningBrush"] = "#E8BA6D", ["ErrorBrush"] = "#FF8B97", ["LogBrush"] = "#101813" };
        foreach (var (key, hex) in colors)
            System.Windows.Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        foreach (Window window in System.Windows.Application.Current.Windows) ApplyTitleBar(window, theme);
    }

    public static void ApplyTitleBar(Window window, string theme)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var dark = theme == "Dark" ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
    }
}
