using System;
using Avalonia;

namespace MyMoney.App;

/// <summary>Entry point of the cross-platform MyMoney app.</summary>
internal static class Program
{
    /// <summary>Starts the app; an optional first argument is a .mmdb file to open.</summary>
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    /// <summary>Configures Avalonia (also used by the XAML previewer).</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
