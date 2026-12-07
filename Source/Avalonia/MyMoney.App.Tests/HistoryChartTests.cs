using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using MyMoney.App.Charts;
using MyMoney.App.Views;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>The History tab (WPF's HistoryBarChart) and the period it filters the transactions to.</summary>
public class HistoryChartTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        // a year earlier, so there are two years
        Account checking = m.Accounts.FindAccount("Checking");
        Transaction t = m.Transactions.NewTransaction(checking);
        t.Date = new DateTime(2025, 6, 15);
        t.Payee = m.Payees.FindPayee("Market", true);
        t.Category = m.Categories.FindCategory("Food:Groceries");
        t.Amount = -10m;
        m.Transactions.AddTransaction(t);
    });

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static HistoryChart Chart(MainWindowDriver app) => app.Window.FindControl<HistoryChart>("HistoryChart")!;

    private static (string Label, decimal Amount)[] Columns(MainWindowDriver app) => Chart(app).Columns.Select(c => (c.Label, c.Amount)).ToArray();

    private static void ClickColumn(MainWindowDriver app, string label)
    {
        BarChart chart = Chart(app).BarChart;
        Rect bar = chart.GetBars().Single(b => b.Value.Label == label).Bounds;
        Point at = chart.TranslatePoint(bar.Center, app.Window)!.Value;
        app.Window.MouseMove(at);
        MainWindowDriver.Settle(50);
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle();
    }

    private static void ShowHistory(MainWindowDriver app)
    {
        app.Get<TabControl>("ChartTabs").SelectedItem = app.Get<TabItem>("TabHistory");
        MainWindowDriver.Settle();
    }

    [AvaloniaTest]
    public void ACategoryShowsItsHistoryByYear()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("CATEGORIES");
        app.Get<TreeView>("CategoryTree").SelectedItem = app.Money.Categories.FindCategory("Food");
        MainWindowDriver.Settle();
        Assert.That(app.Get<TabControl>("ChartTabs").SelectedItem, Is.SameAs(app.Get<TabItem>("TabHistory")), "WPF shows History for a category");
        Assert.That(Columns(app), Is.EqualTo(new[] { ("2025", 10m), ("2026", 165.75m) }), "expenses are drawn as positive amounts");
    }

    [AvaloniaTest]
    public void AnAccountLeavesOutTransfers()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Assert.That(app.Get<TabItem>("TabHistory").IsVisible, Is.True);
        Assert.That(app.Get<TabControl>("ChartTabs").SelectedItem, Is.SameAs(app.Get<TabItem>("TabTrends")), "an account stays on Trends");
        ShowHistory(app);
        Assert.That(Columns(app), Is.EqualTo(new[] { ("2025", -10m), ("2026", 2879.50m) }));
    }

    [AvaloniaTest]
    public void PickingAColumnShowsItsPeriodAndItsMonthsAndDays()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        TransactionsView view = app.Get<TransactionsView>("Transactions");
        app.SelectAccount("Checking");
        ShowHistory(app);
        view.QuickFilter = "Market";
        MainWindowDriver.Settle();
        Assert.That(app.Rows, Has.Count.EqualTo(2));

        ClickColumn(app, "2026");
        Assert.That(view.DateRange, Is.EqualTo((new DateTime(2026, 1, 1), new DateTime(2027, 1, 1))));
        Assert.That(view.QuickFilter, Is.Empty, "WPF clears the search, which could hide the period's rows");
        Assert.That(app.Rows.Select(r => r.Date.Year).Distinct(), Is.EqualTo(new[] { 2026 }));
        Assert.That(app.Rows, Has.Count.EqualTo(3));
        Assert.That(app.Get<Button>("DateRangeButton").IsVisible, Is.True);
        Assert.That(Columns(app), Is.EqualTo(new[] { ("2026", 2879.50m) }));

        app.Get<ComboBox>("HistoryRangeCombo").SelectedItem = HistoryRange.Month;
        MainWindowDriver.Settle();
        Assert.That(Columns(app), Is.EqualTo(new[] { ("11/26", 2879.50m) }));

        ClickColumn(app, "11/26");
        Assert.That(view.DateRange, Is.EqualTo((new DateTime(2026, 11, 1), new DateTime(2026, 12, 1))));
        app.Get<ComboBox>("HistoryRangeCombo").SelectedItem = HistoryRange.Day;
        MainWindowDriver.Settle();
        Assert.That(Columns(app), Is.EqualTo(new[] { ("01", 3000m), ("02", 0m), ("03", -120.50m) }), "the days with amounts, and the empty ones between");

        app.Click("DateRangeButton");
        Assert.That(view.DateRange, Is.Null);
        Assert.That(app.Rows, Has.Count.EqualTo(4));
        Assert.That(app.Get<Button>("DateRangeButton").IsVisible, Is.False);
    }

    [AvaloniaTest]
    public void ThePeriodIsForgottenForAnotherAccount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        TransactionsView view = app.Get<TransactionsView>("Transactions");
        app.SelectAccount("Checking");
        ShowHistory(app);
        ClickColumn(app, "2025");
        Assert.That(app.Rows, Has.Count.EqualTo(1));

        app.SelectAccount("Credit Card");
        Assert.That(view.DateRange, Is.Null);
        Assert.That(app.Rows, Has.Count.EqualTo(2));
        Assert.That(Columns(app).Select(c => c.Label), Is.EqualTo(new[] { "2026" }), "by year again, for the whole account");
    }
}
