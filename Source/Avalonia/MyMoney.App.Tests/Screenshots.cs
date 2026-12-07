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

    /// <summary>The loans view with three years of monthly payments added by hand.</summary>
    [AvaloniaTest]
    public void CaptureLoan()
    {
        string folder = Environment.GetEnvironmentVariable("SCREENSHOTS") ?? Path.GetTempPath();
        using SampleFile file = new SampleFile(m =>
        {
            Walkabout.Data.Account mortgage = m.Accounts.FindAccount("Mortgage");
            m.LoanPayments.Add(new Walkabout.Data.LoanPayment { AccountId = mortgage.Id, Date = new DateTime(2024, 1, 1), Principal = 200000m, Memo = "Borrowed" });
            decimal balance = 200000m;
            for (int i = 1; i <= 36; i++)
            {
                decimal interest = Math.Round(balance * 0.06m / 12, 2);
                m.LoanPayments.Add(new Walkabout.Data.LoanPayment { AccountId = mortgage.Id, Date = new DateTime(2024, 1, 1).AddMonths(i), Principal = -(1500m - interest), Interest = -interest, Memo = "Statement" });
                balance -= 1500m - interest;
            }
        });
        MainWindowDriver app = new MainWindowDriver(file.Path);
        app.Window.Width = 1400;
        app.Window.Height = 800;
        app.SelectAccount("Mortgage");
        MainWindowDriver.Settle(300);
        Save(app, folder, "loan.png");
    }

    private static void Save(MainWindowDriver app, string folder, string name)
    {
        using var frame = app.Window.CaptureRenderedFrame();
        frame!.Save(Path.Combine(folder, name));
        TestContext.Out.WriteLine(Path.Combine(folder, name));
    }
}
