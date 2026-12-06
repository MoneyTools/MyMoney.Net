using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;

namespace MyMoney.App.Tests;

/// <summary>
/// Saves screenshots of the main views, to look at layout. Explicit: run with
/// SCREENSHOTS=/some/folder dotnet test --filter Screenshots
/// </summary>
[Explicit]
public class Screenshots
{
    [AvaloniaTest]
    public void Capture()
    {
        string folder = Environment.GetEnvironmentVariable("SCREENSHOTS") ?? Path.GetTempPath();
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        app.Window.Width = 1400;
        app.Window.Height = 800;
        app.SelectAccount("Brokerage");
        MainWindowDriver.Settle(300);
        Save(app, folder, "brokerage.png");

        app.Get<TabStrip>("AccountTabs").SelectedIndex = 1;
        MainWindowDriver.Settle(500);
        app.Get<Button>("ExpandAllButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.Settle(300);
        Save(app, folder, "portfolio.png");
    }

    private static void Save(MainWindowDriver app, string folder, string name)
    {
        using var frame = app.Window.CaptureRenderedFrame();
        frame!.Save(Path.Combine(folder, name));
        TestContext.Out.WriteLine(Path.Combine(folder, name));
    }
}
