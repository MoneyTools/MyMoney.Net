using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MyMoney.App.Charts;
using MyMoney.App.Reports;
using MyMoney.App.Views;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Utilities;

namespace MyMoney.App.Tests;

/// <summary>The cash flow forecast: the starting bank balance, recurring payments predicted forward, and its options.</summary>
public class CashFlowForecastReportTests
{
    private SampleFile file = null!;

    /// <summary>
    /// Adds to the sample's Checking (balance 2,379.50 from its salary of 3,000 on 2026-11-01, groceries and a transfer)
    /// a monthly salary of 3,000 from Employer on the 1st of July to December, except November which the sample has
    /// (so 6 in all), and a monthly rent of -1,000 to Landlord on the 15th of June to November. Both are recurring every
    /// 30 days (the floor of their mean interval); before today (2026-12-06) Checking holds
    /// 2,379.50 + 5 * 3,000 - 6 * 1,000 = 11,379.50.
    /// </summary>
    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        Account checking = m.Accounts.FindAccount("Checking");
        Category salary = m.Categories.GetOrCreateCategory("Salary", CategoryType.Income);
        Category rent = m.Categories.GetOrCreateCategory("Housing:Rent", CategoryType.Expense);

        void Add(DateTime date, string payee, Category c, decimal amount)
        {
            Transaction t = m.Transactions.NewTransaction(checking);
            t.Date = date;
            t.Payee = m.Payees.FindPayee(payee, true);
            t.Category = c;
            t.Amount = amount;
            m.Transactions.AddTransaction(t);
        }

        foreach (int month in new[] { 7, 8, 9, 10, 12 })
        {
            Add(new DateTime(2026, month, 1), "Employer", salary, 3000m);
        }
        for (int month = 6; month <= 11; month++)
        {
            Add(new DateTime(2026, month, 15), "Landlord", rent, -1000m);
        }
    });

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    [AvaloniaTest]
    public void ForecastsTheNextMonth()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowForecastReport report = new CashFlowForecastReport(app.Money, Cache(app));
        ReportView pane = app.ShowReport(report);

        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Cash Flow Forecast Report for " + DateTime.Today.ToString("D")));
        Assert.That(report.StartingBalance, Is.EqualTo(11379.50m));
        // rent on 12-15 (11-15 + 30 days), then salary on 12-31 (12-01 + 30 days); the next ones are after 2027-01-06
        Assert.That(report.EndingBalance, Is.EqualTo(11379.50m - 1000m + 3000m));
        Assert.That(pane.Writer.Lines, Does.Contain("Starting balance " + Format(11379.50m)));
        Assert.That(pane.Writer.Lines, Does.Contain("Ending balance " + Format(13379.50m)));
        Assert.That(pane.Writer.Lines.Last(), Is.EqualTo("Generated for " + DateTime.Today.ToLongDateString()));

        AreaChart chart = app.Get<AreaChart>("CashFlowForecastChart");
        Assert.That(chart, Is.SameAs(report.Chart));
        IList<ChartDataValue> values = chart.Data!.Series.Single().Values;
        Assert.That(values.Select(v => v.Label), Is.EqualTo(new[] { "Starting Balance", "Housing:Rent", "Salary" }));
        Assert.That(values.Select(v => v.Value), Is.EqualTo(new[] { 11379.50, 10379.50, 13379.50 }));
        Assert.That(values.Select(v => v.Date), Is.EqualTo(new DateTime?[] { DateTime.Today, new DateTime(2026, 12, 15), new DateTime(2026, 12, 31) }));
    }

    [AvaloniaTest]
    public void ToolTipShowsDateBalanceAndAmount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowForecastReport report = new CashFlowForecastReport(app.Money, Cache(app));
        app.ShowReport(report);

        AreaChart chart = report.Chart!;
        IList<ChartDataValue> values = chart.Data!.Series.Single().Values;
        StackPanel tip = (StackPanel)chart.ToolTipGenerator!(values[1])!;
        Assert.That(tip.Children.OfType<TextBlock>().Select(t => t.Text), Is.EqualTo(new[]
        {
            "Housing:Rent",
            "Date " + new DateTime(2026, 12, 15).ToString("D"),
            "Balance " + Format(10379.50m),
            "Amount " + Format(-1000m),
        }));

        // the starting point moved the balance by nothing, so it has no amount
        StackPanel start = (StackPanel)chart.ToolTipGenerator!(values[0])!;
        Assert.That(start.Children.Count, Is.EqualTo(3));
    }

    [AvaloniaTest]
    public void ByYearsForecastsTwelveMonths()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowForecastReport report = new CashFlowForecastReport(app.Money, Cache(app));
        ReportView pane = app.ShowReport(report);
        Assert.That(app.Get<ComboBox>("ForecastInterval").SelectedItem, Is.EqualTo(CashFlowForecastReport.ByMonth));

        ReportWriter before = pane.Writer!;
        app.Get<ComboBox>("ForecastInterval").SelectedItem = CashFlowForecastReport.ByYears;
        MainWindowDriver.WaitUntil(() => pane.Writer != before && pane.Generating.IsCompleted);
        MainWindowDriver.Settle();

        Assert.That(report.ByYear, Is.True);
        // 12 rents (2026-12-15 to 2027-11-15) and 12 salaries (2026-12-31, then monthly to 2027-11-28) before 2027-12-06
        Assert.That(report.EndingBalance, Is.EqualTo(11379.50m - 12 * 1000m + 12 * 3000m));
        Assert.That(pane.Writer!.Lines, Does.Contain("Ending balance " + Format(35379.50m)));
        IList<ChartDataValue> values = report.Chart!.Data!.Series.Single().Values;
        Assert.That(values, Has.Count.EqualTo(25));
        Assert.That(values.Skip(1).Select(v => v.Date), Is.Ordered);
        Assert.That(values[^1].Date, Is.EqualTo(new DateTime(2027, 11, 28)));
    }

    [AvaloniaTest]
    public void NothingRecurringBeforeAnOldReportDate()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowForecastReport report = new CashFlowForecastReport(app.Money, Cache(app));
        ReportView pane = app.ShowReport(report);

        ReportWriter before = pane.Writer!;
        app.Get<CalendarDatePicker>("ReportDatePicker").SelectedDate = new DateTime(2020, 1, 1);
        MainWindowDriver.WaitUntil(() => pane.Writer != before && pane.Generating.IsCompleted);
        MainWindowDriver.Settle();

        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Cash Flow Forecast Report for " + new DateTime(2020, 1, 1).ToString("D")));
        Assert.That(pane.Writer.Lines, Does.Contain("No recurring incomes found in the last 5 years."));
        Assert.That(report.Chart, Is.Null);
    }

    [AvaloniaTest]
    public void NoBankAccounts()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        foreach (Account a in app.Money.Accounts.AllAccounts)
        {
            if (a.Type == AccountType.Checking || a.Type == AccountType.Savings)
            {
                a.Type = AccountType.Cash;
            }
        }
        ReportView pane = app.ShowReport(new CashFlowForecastReport(app.Money, Cache(app)));

        Assert.That(pane.Writer!.Lines, Does.Contain("No bank accounts found, so no cash flow forecast can be generated."));
        Assert.That(pane.Writer.Lines, Does.Not.Contain("Starting balance " + Format(11379.50m)));
    }

    private static string Format(decimal amount) => StringHelpers.GetFormattedAmount(amount, null, 2);

    private static StockQuoteCache Cache(MainWindowDriver app) => app.Get<TransactionsView>("Transactions").QuoteCache!;
}
