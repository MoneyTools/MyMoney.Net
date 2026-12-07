using Avalonia.Controls;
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

    /// <summary>Every loan account in the loans view, every rental building's summary and payments; counts and timings only.</summary>
    [AvaloniaTest]
    public void LoansAndRentals()
    {
        MainWindowDriver app = new MainWindowDriver(Environment.GetEnvironmentVariable("REAL_FILE")!);
        LoansView loans = app.Get<LoansView>("LoansPane");
        foreach (Account a in app.Accounts.Items.OfType<Account>().Where(a => a.Type == AccountType.Loan).ToList())
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                app.SelectAccount(a.Name);
                TestContext.Out.WriteLine($"loan: {watch.ElapsedMilliseconds} ms, {loans.Payments.Count} payments, visible={loans.IsVisible}");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"loan failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        MyMoney.App.Selectors.RentalsSelector rentals = app.Window.FindControl<MyMoney.App.Selectors.RentalsSelector>("Rentals")!; // its section is hidden unless rental management is on
        RentSummaryView summary = app.Window.FindControl<RentSummaryView>("RentSummaryPane")!;
        RentPaymentsView payments = app.Window.FindControl<RentPaymentsView>("RentPaymentsPane")!;
        var w = System.Diagnostics.Stopwatch.StartNew();
        rentals.Refresh();
        TestContext.Out.WriteLine($"rentals: {rentals.Buildings.Count} buildings in {w.ElapsedMilliseconds} ms");
        foreach (RentBuilding b in rentals.Buildings)
        {
            try
            {
                summary.ShowBuilding(b);
                payments.Show(b, null, null);
                TestContext.Out.WriteLine($"building: {b.Years.Count} years, {payments.Payments.Count} payments");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"building failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
