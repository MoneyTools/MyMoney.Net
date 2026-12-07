using Avalonia;
using Avalonia.Styling;

namespace MyMoney.App;

/// <summary>
/// The app's theme (WPF's Theme setting): Light, Dark, or System, which follows the operating system. The value is the
/// one WPF stores ("Light" or "Dark"; WPF reads "System" as Light).
/// </summary>
public static class Themes
{
    public const string System = "System";
    public const string Light = "Light";
    public const string Dark = "Dark";

    /// <summary>The choices, as the Options dialog lists them.</summary>
    public static string[] All { get; } = [System, Light, Dark];

    /// <summary>Shows the app in <paramref name="theme"/> (anything but Light or Dark follows the system).</summary>
    public static void Apply(string? theme)
    {
        if (Application.Current is Application app)
        {
            app.RequestedThemeVariant = theme switch
            {
                Light => ThemeVariant.Light,
                Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }
    }

    /// <summary>The theme now showing, Light or Dark (what System resolved to).</summary>
    public static string Showing => Application.Current?.ActualThemeVariant == ThemeVariant.Dark ? Dark : Light;

    /// <summary>The other one of Light and Dark (WPF's Ctrl+L).</summary>
    public static string Toggled => Showing == Dark ? Light : Dark;
}
