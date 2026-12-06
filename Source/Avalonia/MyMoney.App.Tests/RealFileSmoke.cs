using Avalonia.Controls.Primitives;
using Avalonia.Headless.NUnit;
using MyMoney.App.Views;
using Walkabout.Data;

namespace MyMoney.App.Tests;

[Explicit]
public class RealFileSmoke
{
    [AvaloniaTest]
    public void PortfolioOfEveryInvestmentAccount()
    {
        string path = Environment.GetEnvironmentVariable("REAL_FILE")!;
        MainWindowDriver app = new MainWindowDriver(path);
        int ok = 0, failed = 0;
        foreach (Account a in app.Accounts.Items.OfType<Account>().Where(a => a.IsInvestmentAccount).ToList())
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            app.SelectAccount(a.Name);
            app.Get<TabStrip>("AccountTabs").SelectedIndex = 1;
            ReportView view = app.Get<ReportView>("PortfolioView");
            MainWindowDriver.WaitUntil(() => view.Writer != null && view.Generating.IsCompleted && (view.Report as MyMoney.App.Reports.PortfolioReport)?.Account == a, 60000);
            string error = app.Get<Avalonia.Controls.TextBlock>("ErrorText").Text ?? "";
            if (error.Length > 0) { failed++; TestContext.Out.WriteLine($"account #{ok + failed}: {error}"); } else { ok++; }
            TestContext.Out.WriteLine($"account #{ok + failed}: {watch.ElapsedMilliseconds} ms, {view.Writer?.Lines.Count} lines");
        }
        TestContext.Out.WriteLine($"ok={ok} failed={failed}");
    }

    [AvaloniaTest]
    public void EveryReport()
    {
        MainWindowDriver app = new MainWindowDriver(Environment.GetEnvironmentVariable("REAL_FILE")!);
        ReportView pane = app.Get<ReportView>("ReportPane");
        foreach (string item in ReportsMenuTests.Items)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            app.ClickMenu(item);
            MainWindowDriver.WaitUntil(() => pane.Writer != null && pane.Generating.IsCompleted, 120000);
            MainWindowDriver.Settle();
            TestContext.Out.WriteLine($"{item}: {watch.ElapsedMilliseconds} ms, {pane.Writer?.Lines.Count} lines, error='{app.Get<Avalonia.Controls.TextBlock>("ErrorText").Text}'");
        }
    }
}
