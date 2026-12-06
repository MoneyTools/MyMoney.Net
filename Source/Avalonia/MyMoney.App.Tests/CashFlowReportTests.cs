using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Reports;
using MyMoney.App.Views;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>The cash flow report: totals by category and interval, its options and its drill down.</summary>
public class CashFlowReportTests
{
    private SampleFile file = null!;

    /// <summary>
    /// Adds, in 2015 and 2016 (years the sample's own data is not in): salary 1,000 (2015) and 2,000 (2016);
    /// groceries -100 (2015); flights -300 (2016); a split of -250 (groceries -50, flights -150, 50 unassigned) in 2016;
    /// 40 without a category (2016); a void -999 of groceries and a -70 of groceries in an asset account (both left out);
    /// and a bonus of 777 today.
    /// </summary>
    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        Account checking = m.Accounts.FindAccount("Checking");
        Category salary = m.Categories.GetOrCreateCategory("Salary", CategoryType.Income);
        Category bonus = m.Categories.GetOrCreateCategory("Bonus", CategoryType.Income);
        Category groceries = m.Categories.GetOrCreateCategory("Food:Groceries", CategoryType.Expense);
        Category flights = m.Categories.GetOrCreateCategory("Travel:Flights", CategoryType.Expense);
        Account house = m.Accounts.AddAccount("House");
        house.Type = AccountType.Asset;

        Transaction Add(Account a, DateTime date, Category? c, decimal amount, TransactionStatus status = TransactionStatus.None)
        {
            Transaction t = m.Transactions.NewTransaction(a);
            t.Date = date;
            t.Category = c;
            t.Amount = amount;
            t.Status = status;
            m.Transactions.AddTransaction(t);
            return t;
        }

        Add(checking, new DateTime(2015, 3, 1), salary, 1000m);
        Add(checking, new DateTime(2016, 3, 1), salary, 2000m);
        Add(checking, new DateTime(2015, 4, 1), groceries, -100m);
        Add(checking, new DateTime(2016, 5, 1), flights, -300m);
        Add(checking, new DateTime(2016, 7, 1), null, 40m);
        Add(checking, new DateTime(2016, 8, 1), groceries, -999m, TransactionStatus.Void);
        Add(house, new DateTime(2016, 8, 1), groceries, -70m);

        Transaction split = Add(checking, new DateTime(2016, 6, 1), m.Categories.Split, -250m);
        Split food = split.NonNullSplits.AddSplit();
        food.Category = groceries;
        food.Amount = -50m;
        Split travel = split.NonNullSplits.AddSplit();
        travel.Category = flights;
        travel.Amount = -150m;

        Add(checking, DateTime.Today, bonus, 777m);
    });

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    [AvaloniaTest]
    public void TotalsByCategoryAndYear()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowReport report = TwoYears(app.Money);
        ReportView pane = app.ShowReport(report);

        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Cash Flow Report "));
        Assert.That(pane.Writer.Lines, Does.Contain("from " + new DateTime(2015, 1, 1).ToString("d") + " to " + new DateTime(2017, 1, 1).ToString("d")));
        Assert.That(report.Columns, Is.EqualTo(new[] { "2015", "2016" }));

        Dictionary<string, string[]> rows = Table(pane);
        Assert.That(rows[""], Is.EqualTo(new[] { "2015", "2016" }), "the header row");
        Assert.That(rows["Income"], Is.EqualTo(N(1000, 2000)));
        Assert.That(rows["Salary"], Is.EqualTo(N(1000, 2000)));
        // groceries roll up into Food; the split's parts count under their own categories
        Assert.That(rows["Food"], Is.EqualTo(N(-100, -50)));
        Assert.That(rows["Travel"], Is.EqualTo(N(null, -450)));
        Assert.That(rows["Expenses"], Is.EqualTo(N(-100, -500)));
        Assert.That(rows["Investments"], Is.EqualTo(N(0, 0)));
        Assert.That(rows["Unknown"], Is.EqualTo(N(0, -10)), "40 uncategorized and the split's 50 unassigned");
        Assert.That(rows["Unknown#2"], Is.EqualTo(N(null, 40)), "the Unknown category");
        Assert.That(rows["UnassignedSplit"], Is.EqualTo(N(null, -50)));
        Assert.That(rows["Total"], Is.EqualTo(N(900, 1490)));
        Assert.That(pane.Writer.Lines.Any(l => l.StartsWith("Net cash flow for this period is ") && l.Contains(2390m.ToString("N0"))), Is.True);
        Assert.That(rows.ContainsKey("Bonus"), Is.False, "today's bonus is outside the range");

        // income, expenses, investments and unknown are expandable groups, collapsed at first
        Assert.That(pane.Writer.CanExpandCollapse, Is.True);
        Assert.That(VisibleTexts(pane), Does.Not.Contain("Salary"));
        app.Get<Button>("ExpandAllButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.Settle();
        Assert.That(VisibleTexts(pane), Does.Contain("Salary"));
    }

    [AvaloniaTest]
    public void DefaultsToFiveYearsEndingThisYear()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowReport report = new CashFlowReport(app.Money);
        ReportView pane = app.ShowReport(report);

        int year = DateTime.Today.Year;
        string[] years = Enumerable.Range(year - 4, 5).Select(y => y.ToString(CultureInfo.InvariantCulture)).ToArray();
        Assert.That(report.Columns, Is.EqualTo(years));
        Assert.That(report.StartDate, Is.EqualTo(new DateTime(year - 4, 1, 1)));
        Assert.That(report.EndDate, Is.EqualTo(new DateTime(year + 1, 1, 1)));
        Assert.That(Table(pane)["Bonus"].Last(), Is.EqualTo(777m.ToString("N0")));
    }

    [AvaloniaTest]
    public void FiscalYearColumnsAreNamedForTheYearTheyEnd()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);

        // July to June: the default covers the five fiscal years up to the one today is in
        CashFlowReport defaults = new CashFlowReport(app.Money, 6);
        DateTime today = DateTime.Today;
        int lastFiscalYear = today.Month >= 7 ? today.Year + 1 : today.Year;
        Assert.That(defaults.EndDate, Is.EqualTo(new DateTime(lastFiscalYear, 7, 1)));
        Assert.That(defaults.StartDate, Is.EqualTo(new DateTime(lastFiscalYear - 5, 7, 1)));

        CashFlowReport report = new CashFlowReport(app.Money, 6) { StartDate = new DateTime(2014, 7, 1), EndDate = new DateTime(2016, 7, 1) };
        ReportView pane = app.ShowReport(report);
        Assert.That(report.Columns, Is.EqualTo(new[] { "FY2015", "FY2016" }));
        Dictionary<string, string[]> rows = Table(pane);
        // FY2016 (July 2015 to June 2016) has 2016's salary, flights, and split but not July's 40
        Assert.That(rows["Salary"], Is.EqualTo(N(1000, 2000)));
        Assert.That(rows["Travel"], Is.EqualTo(N(null, -450)));
        Assert.That(rows["Total"], Is.EqualTo(N(900, 1450)));
    }

    [AvaloniaTest]
    public void ChangingTheIntervalShowsMonths()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowReport report = TwoYears(app.Money);
        ReportView pane = app.ShowReport(report);
        ReportWriter before = pane.Writer!;

        app.Get<ComboBox>("CashFlowInterval").SelectedItem = CashFlowReport.ByMonth;
        MainWindowDriver.WaitUntil(() => pane.Writer != before && pane.Generating.IsCompleted);
        MainWindowDriver.Settle();

        Assert.That(report.ByYear, Is.False);
        Assert.That(report.Columns.Count, Is.EqualTo(24));
        Assert.That(report.Columns.First(), Is.EqualTo(new DateTime(2015, 1, 1).ToString("MM/yyyy")));
        Dictionary<string, string[]> rows = Table(pane);
        string[] salary = rows["Salary"];
        Assert.That(salary[2], Is.EqualTo(1000m.ToString("N0")), "March 2015");
        Assert.That(salary[14], Is.EqualTo(2000m.ToString("N0")), "March 2016");
        Assert.That(salary.Count(s => s.Length > 0), Is.EqualTo(2));
        Assert.That(rows["Total"][16], Is.EqualTo((-300m).ToString("N0")), "May 2016");
    }

    [AvaloniaTest]
    public void ChangingTheDatesRegenerates()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowReport report = TwoYears(app.Money);
        ReportView pane = app.ShowReport(report);
        ReportWriter before = pane.Writer!;

        app.Get<CalendarDatePicker>("CashFlowStartDate").SelectedDate = new DateTime(2016, 1, 1);
        MainWindowDriver.WaitUntil(() => pane.Writer != before && pane.Generating.IsCompleted);
        MainWindowDriver.Settle();

        Assert.That(report.Columns, Is.EqualTo(new[] { "2016" }));
        Assert.That(Table(pane)["Total"], Is.EqualTo(N(1490)));
    }

    [AvaloniaTest]
    public void AnAmountDrillsDownToItsTransactions()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        CashFlowReport report = TwoYears(app.Money);
        List<object> targets = [];
        report.Navigate += (_, target) => targets.Add(target);
        ReportView pane = app.ShowReport(report);
        app.Get<Button>("ExpandAllButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.Settle();

        TextBlock link = pane.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == (-450m).ToString("N0") && IsLink(t));
        Click(app, link);

        TransactionList list = targets.OfType<TransactionList>().Single();
        Assert.That(list.Caption, Is.EqualTo("Travel 2016"));
        // the flight and the split's flights part
        Assert.That(list.Transactions.Select(t => t.Amount).OrderBy(a => a), Is.EqualTo(new[] { -300m, -150m }));
        Assert.That(app.Caption, Is.EqualTo("Travel 2016"));
        Assert.That(app.Get<ReportView>("ReportPane").IsVisible, Is.False, "the transactions replace the report");
        Assert.That(app.Rows.Count, Is.EqualTo(2));
    }

    [AvaloniaTest]
    public void GroupTotalsAreNotLinks()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(TwoYears(app.Money));
        string[] links = pane.GetVisualDescendants().OfType<TextBlock>().Where(t => IsLink(t)).Select(t => t.Text ?? string.Empty).ToArray();
        Assert.That(links, Does.Not.Contain(1490m.ToString("N0")));
        Assert.That(links, Does.Contain((-450m).ToString("N0")));
    }

    private static CashFlowReport TwoYears(MoneyData money)
        => new CashFlowReport(money) { StartDate = new DateTime(2015, 1, 1), EndDate = new DateTime(2017, 1, 1) };

    private static string[] N(params decimal?[] values) => values.Select(v => v?.ToString("N0") ?? string.Empty).ToArray();

    /// <summary>
    /// The report table's rows by their label (the second column; a repeated label gets "#2"), with the text of each
    /// amount column.
    /// </summary>
    private static Dictionary<string, string[]> Table(ReportView pane)
    {
        Grid grid = pane.GetVisualDescendants().OfType<Grid>().First(g => g.ColumnDefinitions.Count > 2 && g.ColumnDefinitions[0].Width.Value == 20);
        Dictionary<string, string[]> rows = [];
        IEnumerable<IGrouping<int, StackPanel>> cellsByRow = grid.Children.OfType<StackPanel>().GroupBy(Grid.GetRow);
        foreach (IGrouping<int, StackPanel> row in cellsByRow)
        {
            Dictionary<int, string> cells = row.ToDictionary(Grid.GetColumn, c => string.Join(" ", c.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
            string label = cells.GetValueOrDefault(1, string.Empty);
            if (rows.ContainsKey(label))
            {
                // the Unknown category's row under the Unknown group
                label += "#2";
            }
            rows[label] = Enumerable.Range(2, grid.ColumnDefinitions.Count - 2).Select(i => cells.GetValueOrDefault(i, string.Empty)).ToArray();
        }
        return rows;
    }

    private static void Click(MainWindowDriver app, Control target)
    {
        Point at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), app.Window)!.Value;
        app.Window.MouseMove(at);
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle();
    }

    private static bool IsLink(TextBlock text) => text.Foreground == ReportWriter.HyperlinkBrush;

    private static string[] VisibleTexts(ReportView pane)
        => pane.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty).ToArray();
}
