using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Charts;
using MyMoney.App.Reports;
using MyMoney.App.Views;
using Walkabout.Data;
using Walkabout.StockQuotes;
using PieChart = MyMoney.App.Reports.PieChart;

namespace MyMoney.App.Tests;

/// <summary>The net worth statement: its sections and totals, charts and drill downs.</summary>
public class NetWorthReportTests
{
    [AvaloniaTest]
    public void SummarizesEachSectionWithATotal()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        ReportView pane = app.ShowReport(new NetWorthReport(app.Money, Cache(app)));

        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Net Worth Statement as of " + DateTime.Today.ToString("D")));
        string[] texts = MainWindowDriver.Texts(pane);
        // each row: its caption then its amount
        AssertRow(texts, "Cash", "$2,379.50"); // Checking (the closed Old Savings is empty)
        AssertRow(texts, "Investment Cash", "$1,000.00"); // Brokerage: 5,000.00 in, 4,000.00 spent on MSFT
        AssertRow(texts, "Equities", "$4,500.00"); // 10 MSFT at 450.00
        AssertRow(texts, "Credit", "$454.75"); // the 500.00 payment less 45.25 of groceries
        AssertRow(texts, "Total", "$8,334.25");
        Assert.That(texts, Does.Contain("Taxable Assets"));
        Assert.That(texts, Does.Contain("Liabilities"));
        Assert.That(texts, Does.Not.Contain("Tax Deferred Assets"), "no tax-deferred account");
        Assert.That(texts, Does.Not.Contain("Mortgage"), "the empty loan has no row");
        Assert.That(texts, Does.Contain("Generated for " + DateTime.Today.ToLongDateString()));

        // sections in the WPF order
        int Index(string text) => Array.IndexOf(texts, text);
        Assert.That(Index("Cash"), Is.LessThan(Index("Taxable Assets")));
        Assert.That(Index("Taxable Assets"), Is.LessThan(Index("Equities")));
        Assert.That(Index("Equities"), Is.LessThan(Index("Liabilities")));
        Assert.That(Index("Liabilities"), Is.LessThan(Index("Credit")));

        // the pie chart has the assets, not the credit card
        PieChart pie = pane.GetVisualDescendants().OfType<PieChart>().Single();
        Assert.That(pie.Values.Select(v => v.Label), Is.EqualTo(new[] { "Cash", "Investment Cash", "Equities" }));
    }

    [AvaloniaTest]
    public void TaxDeferredAccountsHaveTheirOwnSection()
    {
        using SampleFile file = new SampleFile(m =>
        {
            Account ira = m.Accounts.AddAccount("IRA");
            ira.Type = AccountType.Retirement;
            ira.TaxStatus = TaxStatus.TaxDeferred;
            Security vti = m.Securities.FindSymbol("VTI", false);
            vti.SecurityType = SecurityType.ETF;
            vti.Price = 200m;
            Transaction deposit = m.Transactions.NewTransaction(ira);
            deposit.Date = new DateTime(2026, 10, 1);
            deposit.Amount = 2000m;
            m.Transactions.AddTransaction(deposit);
            Transaction buy = m.Transactions.NewTransaction(ira);
            buy.Date = new DateTime(2026, 10, 2);
            buy.Amount = -1400m;
            buy.InvestmentType = InvestmentType.Buy;
            buy.InvestmentSecurity = vti;
            buy.InvestmentUnits = 7m;
            buy.InvestmentUnitPrice = 200m;
            m.Transactions.AddTransaction(buy);
        });
        MainWindowDriver app = new MainWindowDriver(file.Path);
        ReportView pane = app.ShowReport(new NetWorthReport(app.Money, Cache(app)));

        string[] texts = MainWindowDriver.Texts(pane);
        AssertRow(texts, "Tax-Deferred Cash", "$600.00");
        Assert.That(texts, Does.Contain("Tax Deferred Assets"));
        AssertRow(texts, Security.GetSecurityTypeCaption(SecurityType.ETF), "$1,400.00");
        AssertRow(texts, "Total", "$10,334.25");
        Assert.That(Array.IndexOf(texts, "Tax Deferred Assets"), Is.LessThan(Array.IndexOf(texts, "Taxable Assets")));
    }

    [AvaloniaTest]
    public void CashRowDrillsIntoTheBankAccountsAndBack()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        ReportView pane = app.ShowReport(new NetWorthReport(app.Money, Cache(app)));

        ClickLink(app, pane, "Cash");
        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Bank Account Cash Balances"));
        string[] texts = MainWindowDriver.Texts(pane);
        AssertRow(texts, "Checking", "$2,379.50");
        Assert.That(texts, Does.Not.Contain("Credit Card"));
        Assert.That(app.Get<Button>("BackButton").IsVisible, Is.True);

        Back(app, pane);
        Assert.That(pane.Writer!.Lines.First(), Does.StartWith("Net Worth Statement as of "));

        // an account in the group links to its transactions
        ClickLink(app, pane, "Cash");
        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Bank Account Cash Balances"));
        ClickLink(app, pane, "Checking", wait: false);
        Assert.That(app.Caption, Is.EqualTo("Checking"));
    }

    [AvaloniaTest]
    public void SecurityTypeDrillsIntoThePortfolioAndBack()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        NetWorthReport report = new NetWorthReport(app.Money, Cache(app));
        ReportView pane = app.ShowReport(report);

        ClickLink(app, pane, "Equities");
        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Investment Portfolio - Taxable Equities"));
        Assert.That(report.SelectedSecurityGroup?.Type, Is.EqualTo(SecurityType.Equity));
        Assert.That(MainWindowDriver.Texts(pane), Does.Contain("Microsoft"));

        Back(app, pane);
        Assert.That(pane.Writer!.Lines.First(), Does.StartWith("Net Worth Statement as of "));
        Assert.That(app.Get<Button>("BackButton").IsVisible, Is.False);
    }

    [AvaloniaTest]
    public void PieSliceDrillsIntoItsGroup()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        ReportView pane = app.ShowReport(new NetWorthReport(app.Money, Cache(app)));
        PieChart pie = pane.GetVisualDescendants().OfType<PieChart>().Single();
        ChartValue investmentCash = pie.Values.Single(v => v.Label == "Investment Cash");

        Point inside = Enumerable.Range(0, 144)
            .Select(i => i * Math.PI / 72)
            .Select(a => new Point(pie.Bounds.Width / 2 + 80 * Math.Cos(a), pie.Bounds.Height / 2 + 80 * Math.Sin(a)))
            .First(p => pie.HitTestSlice(p) == investmentCash);
        Click(app, pie, inside);
        MainWindowDriver.WaitUntil(() => pane.Generating.IsCompleted);
        MainWindowDriver.Settle();
        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Investment Account Cash Balances"));
        AssertRow(MainWindowDriver.Texts(pane), "Brokerage", "$1,000.00");
    }

    [AvaloniaTest]
    public void HistoryChartHasABarPerYearAndPicksTheReportDate()
    {
        DateTime oldest = DateTime.Today.AddYears(-3).AddDays(-10);
        using SampleFile file = new SampleFile(m =>
        {
            Transaction t = m.Transactions.NewTransaction(m.Accounts.FindAccount("Checking"));
            t.Date = oldest;
            t.Amount = 100m;
            m.Transactions.AddTransaction(t);
        });
        MainWindowDriver app = new MainWindowDriver(file.Path);
        app.Window.Height = 1200;
        NetWorthReport report = new NetWorthReport(app.Money, Cache(app));
        ReportView pane = app.ShowReport(report);
        MainWindowDriver.WaitUntil(() => report.HistoryCompleted.IsCompleted);
        MainWindowDriver.Settle();

        BarChart chart = report.HistoricalChart!;
        IList<ChartDataValue> years = chart.Data!.Series[0].Values;
        int year = DateTime.Today.Year;
        Assert.That(years.Select(v => v.Label), Is.EqualTo(new[] { $"{year - 3}", $"{year - 2}", $"{year - 1}", $"{year}" }), "oldest first");
        Assert.That(years[0].Value, Is.EqualTo(100), "only the old deposit three years ago");
        Assert.That(years[^1].Value, Is.EqualTo(8434.25).Within(0.001), "this year's total");
        Assert.That(chart.GetBars(), Has.Count.EqualTo(4));

        // clicking a year shows the statement as of then; Back returns to today
        chart.BringIntoView();
        MainWindowDriver.Settle();
        Click(app, chart, chart.GetBars()[0].Bounds.Center);
        MainWindowDriver.WaitUntil(() => pane.Generating.IsCompleted);
        MainWindowDriver.Settle();
        DateTime then = (DateTime)years[0].UserData!;
        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Net Worth Statement as of " + then.ToString("D")));
        AssertRow(MainWindowDriver.Texts(pane), "Total", "$100.00");

        Back(app, pane);
        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Net Worth Statement as of " + DateTime.Today.ToString("D")));
    }

    [AvaloniaTest]
    public void AnEmptyFileHasAZeroStatement()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        Walkabout.Data.MyMoney empty = new Walkabout.Data.MyMoney();
        NetWorthReport report = new NetWorthReport(empty, new StockQuoteCache(empty, new DownloadLog()));
        ReportView pane = app.ShowReport(report);
        string[] texts = MainWindowDriver.Texts(pane);
        AssertRow(texts, "N/A", "$0.00");
        AssertRow(texts, "Total", "$0.00");
        Assert.That(report.HistoricalChart!.GetBars(), Has.Count.EqualTo(1));
    }

    private static StockQuoteCache Cache(MainWindowDriver app) => app.Get<TransactionsView>("Transactions").QuoteCache!;

    /// <summary>Asserts <paramref name="caption"/> is followed by <paramref name="amount"/>.</summary>
    private static void AssertRow(string[] texts, string caption, string amount)
    {
        Assert.That(texts, Does.Contain(caption), $"no row {caption}");
        string?[] following = texts.Select((t, i) => t == caption ? texts.ElementAtOrDefault(i + 1) : null).Where(t => t != null).ToArray();
        Assert.That(following, Does.Contain(amount), caption);
    }

    private static void ClickLink(MainWindowDriver app, ReportView pane, string text, bool wait = true)
    {
        TextBlock link = pane.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text && t.Foreground == ReportWriter.HyperlinkBrush);
        Click(app, link, new Point(link.Bounds.Width / 2, link.Bounds.Height / 2));
        if (wait)
        {
            MainWindowDriver.WaitUntil(() => pane.Generating.IsCompleted);
            MainWindowDriver.Settle();
        }
    }

    private static void Back(MainWindowDriver app, ReportView pane)
    {
        app.Get<Button>("BackButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.WaitUntil(() => pane.Generating.IsCompleted);
        MainWindowDriver.Settle();
    }

    /// <summary>Clicks <paramref name="target"/> at <paramref name="point"/> (in its own coordinates) with the headless mouse.</summary>
    private static void Click(MainWindowDriver app, Visual target, Point point)
    {
        Point at = target.TranslatePoint(point, app.Window)!.Value;
        app.Window.MouseMove(at);
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle();
    }
}
