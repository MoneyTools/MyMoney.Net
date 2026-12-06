using Avalonia;
using Avalonia.Headless;
using MyMoney.App.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace MyMoney.App.Tests;

/// <summary>Runs the real <see cref="App"/> on Avalonia's headless platform.</summary>
public static class TestApp
{
    /// <summary>Configures the app for the headless test session.</summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UseSkia() // real rendering, so Screenshots can capture frames
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
