using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Reports;
using MyMoney.App.Views;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>The Portfolio tab of investment accounts.</summary>
public class PortfolioTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    [AvaloniaTest]
    public void OnlyInvestmentAccountsHaveAPortfolio()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Assert.That(app.Get<TabStrip>("AccountTabs").IsVisible, Is.False);

        app.SelectAccount("Brokerage");
        Assert.That(app.Get<TabStrip>("AccountTabs").IsVisible, Is.True);
        Assert.That(app.Get<TabStrip>("AccountTabs").SelectedIndex, Is.EqualTo(0), "transactions first");
    }

    [AvaloniaTest]
    public void PortfolioSummarizesHoldingsAndCash()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView view = ShowPortfolio(app, "Brokerage");

        Assert.That(view.Writer!.Lines, Does.Contain("Investment Portfolio Summary for Brokerage"));
        Assert.That(view.Writer.Lines, Does.Contain("Taxable Equities"), "the holdings section for the security type");
        string[] texts = Texts(view);
        // 10 MSFT at 450 (bought at 400), and 1,000 cash left of the 5,000 deposit
        Assert.That(texts, Does.Contain("Microsoft"));
        Assert.That(texts, Does.Contain("4,500.00"));
        Assert.That(texts, Does.Contain("500.00"), "the gain");
        Assert.That(texts, Does.Contain("Cash"));
        Assert.That(texts, Does.Contain("$1,000.00"));
        Assert.That(texts, Does.Contain("$5,500.00"), "the total");
        Assert.That(app.Get<Button>("NewButton").IsVisible, Is.False, "no transaction buttons over the portfolio");
    }

    [AvaloniaTest]
    public void PurchasesExpandUnderTheirSecurity()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView view = ShowPortfolio(app, "Brokerage");
        string bought = new DateTime(2026, 10, 2).ToShortDateString();
        Assert.That(VisibleTexts(view), Does.Not.Contain(bought), "purchases start collapsed");

        app.Get<Button>("ExpandAllButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.Settle();
        Assert.That(VisibleTexts(view), Does.Contain(bought));

        app.Get<Button>("CollapseAllButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.Settle();
        Assert.That(VisibleTexts(view), Does.Not.Contain(bought));
    }

    [AvaloniaTest]
    public void PortfolioFollowsTheAccountAndItsEdits()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ShowPortfolio(app, "Brokerage");

        // back on the transactions, buy 10 more: the portfolio shows 20 when shown again
        app.Get<TabStrip>("AccountTabs").SelectedIndex = 0;
        MainWindowDriver.Settle();
        Transaction buy = app.Rows.Single(r => r.InvestmentType == InvestmentType.Buy);
        Assert.That(app.EditCell(buy, "Units", "20"), Is.True);

        ReportView view = ShowPortfolio(app, "Brokerage");
        Assert.That(Texts(view), Does.Contain("20.00"));
        Assert.That(Texts(view), Does.Contain("9,000.00"));
    }

    [AvaloniaTest]
    public void ClickingASecurityShowsItsTransactions()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView view = ShowPortfolio(app, "Brokerage");

        TextBlock link = view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Microsoft" && t.Cursor != null);
        Click(app, link, new Point(link.Bounds.Width / 2, link.Bounds.Height / 2));
        Assert.That(app.Caption, Does.Contain("MSFT").Or.Contain("Microsoft"));
        Assert.That(app.Get<TabStrip>("AccountTabs").IsVisible, Is.False);
    }

    [AvaloniaTest]
    public void PieSliceDrillsIntoASecurityTypeAndBack()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView view = ShowPortfolio(app, "Brokerage");
        PieChart chart = view.GetVisualDescendants().OfType<PieChart>().Single();
        ChartValue equities = chart.Values.Single(v => v.UserData is SecurityGroup);

        // click somewhere inside the equities slice
        Point inside = Enumerable.Range(0, 72)
            .Select(i => i * Math.PI / 36)
            .Select(a => new Point(chart.Bounds.Width / 2 + 60 * Math.Cos(a), chart.Bounds.Height / 2 + 60 * Math.Sin(a)))
            .First(p => chart.HitTestSlice(p) == equities);
        Click(app, chart, inside);
        MainWindowDriver.WaitUntil(() => view.Generating.IsCompleted);
        MainWindowDriver.Settle();
        Assert.That(view.Writer!.Lines.First(), Does.StartWith("Investment Portfolio - "));
        Assert.That(app.Get<Button>("BackButton").IsVisible, Is.True);

        app.Get<Button>("BackButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.WaitUntil(() => view.Generating.IsCompleted);
        MainWindowDriver.Settle();
        Assert.That(view.Writer!.Lines.First(), Is.EqualTo("Investment Portfolio Summary for Brokerage"));
    }

    [AvaloniaTest]
    public void ReportsMenuShowsThePortfolioOfEveryAccount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.ClickMenu("MenuReportsInvestment");
        ReportView pane = app.Get<ReportView>("ReportPane");
        MainWindowDriver.WaitUntil(() => pane.Writer != null && pane.Generating.IsCompleted);
        MainWindowDriver.Settle();

        Assert.That(pane.IsVisible && !app.Get<TransactionsView>("Transactions").IsVisible, Is.True, "the report replaces the transactions");
        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Investment Portfolio Summary"));
        Assert.That(Texts(pane), Does.Contain("Taxable Equities"));
        Assert.That(Texts(pane), Does.Contain("$4,500.00"));

        // picking an account in the sidebar returns to the transactions, even the one picked before
        app.SelectAccount("Checking");
        Assert.That(pane.IsVisible, Is.False);
        Assert.That(app.Caption, Is.EqualTo("Checking"));
    }

    private static ReportView ShowPortfolio(MainWindowDriver app, string account)
    {
        app.SelectAccount(account);
        app.Get<TabStrip>("AccountTabs").SelectedIndex = 1;
        ReportView view = app.Get<ReportView>("PortfolioView");
        MainWindowDriver.WaitUntil(() => view.Writer != null && view.Generating.IsCompleted);
        MainWindowDriver.Settle();
        Assert.That(view.IsVisible, Is.True);
        Assert.That(app.Get<TextBlock>("ErrorText").Text, Is.Empty.Or.Null);
        return view;
    }

    /// <summary>Clicks <paramref name="target"/> at <paramref name="point"/> (in its own coordinates) with the headless mouse.</summary>
    private static void Click(MainWindowDriver app, Visual target, Point point)
    {
        // the chart tabs under the view leave less room: scroll the target to the top of the report first
        if (target.FindAncestorOfType<ScrollViewer>() is { Content: Visual content } scroller
            && target.TranslatePoint(point, content) is Point inContent)
        {
            scroller.Offset = new Vector(scroller.Offset.X, Math.Max(0, inContent.Y - 20));
            MainWindowDriver.Settle(50);
        }
        Point at = target.TranslatePoint(point, app.Window)!.Value;
        app.Window.MouseMove(at);
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle();
    }

    private static string[] Texts(ReportView view)
        => view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).ToArray();

    private static string[] VisibleTexts(ReportView view)
        => view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty).ToArray();
}
