using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using MyMoney.App.Charts;
using Walkabout.Data;
using Walkabout.Views;

namespace MyMoney.App.Tests;

/// <summary>The graph area under the transactions, and its Trends tab (WPF's TrendGraph).</summary>
public class TrendGraphTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static TrendGraph Graph(MainWindowDriver app) => app.Get<TrendGraph>("TransactionGraph");

    private static ChartDataSeries Shown(MainWindowDriver app) => Graph(app).SelectedSeries!;

    private static void ClickItem(MainWindowDriver app, string name)
    {
        MenuItem item = Graph(app).ContextMenu!.Items.OfType<MenuItem>().Single(i => i.Name == name);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();
    }

    [AvaloniaTest]
    public void AnAccountShowsItsBalanceOverTheLastYear()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Assert.That(app.Get<TabControl>("ChartTabs").IsVisible, Is.True);
        Assert.That(app.Get<TabItem>("TabTrends").IsSelected, Is.True);

        TrendGraph graph = Graph(app);
        Assert.That(graph.Generator, Is.InstanceOf<TransactionGraphGenerator>());
        Assert.That((graph.Start, graph.End), Is.EqualTo((DateTime.Today.AddYears(-1), DateTime.Today)));
        ChartDataSeries series = Shown(app);
        Assert.That(series.Values, Has.Count.EqualTo((graph.End - graph.Start).Days + 1), "one value per day");
        Assert.That(series.Values[^1].Value, Is.EqualTo(2379.50).Within(0.001), "today's value is the balance");
        Assert.That(series.Flipped, Is.False);

        ChartDataValue day3 = series.Values[(new DateTime(2026, 11, 3) - graph.Start).Days];
        Assert.That(day3.Value, Is.EqualTo(2879.50).Within(0.001));
        Assert.That(((Transaction)day3.UserData!).Payee!.Name, Is.EqualTo("Market"));
    }

    [AvaloniaTest]
    public void ACreditCardAndAnExpenseCategoryAreDrawnFlipped()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Credit Card");
        Assert.That(Shown(app).Flipped, Is.True, "a credit card's balance is negative: WPF draws it upward");

        app.OpenSection("CATEGORIES");
        app.Get<TreeView>("CategoryTree").SelectedItem = app.Money.Categories.FindCategory("Food");
        MainWindowDriver.Settle();
        Assert.That(app.Get<MyMoney.App.Views.TransactionsView>("Transactions").ViewName, Is.EqualTo(TransactionViewName.ByCategory));
        Assert.That(Shown(app).Flipped, Is.True);
        Assert.That(Shown(app).Values[^1].Value, Is.EqualTo(-165.75).Within(0.001), "both groceries, in both accounts");
    }

    [AvaloniaTest]
    public void TheChartsHideWhenAReportIsShown()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Assert.That(app.Get<TabControl>("ChartTabs").IsVisible, Is.True);
        app.ClickMenu("MenuReportsNetWorth");
        MainWindowDriver.Settle();
        Assert.That(app.Get<TabControl>("ChartTabs").IsVisible, Is.False);
        app.SelectAccount("Credit Card");
        Assert.That(app.Get<TabControl>("ChartTabs").IsVisible, Is.True);
    }

    [AvaloniaTest]
    public void EditingATransactionRedrawsTheGraph()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction market = app.Rows.Single(r => r.Payee?.Name == "Market");
        market.Amount = -20.50m;
        MainWindowDriver.Settle();
        Assert.That(Shown(app).Values[^1].Value, Is.EqualTo(2479.50).Within(0.001));
    }

    [AvaloniaTest]
    public void ClickingThePointOfATransactionSelectsIt()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.Grid.SelectedItem = null;
        TrendGraph graph = Graph(app);
        ChartDataValue value = Shown(app).Values[(new DateTime(2026, 11, 10) - graph.Start).Days];
        Transaction market = (Transaction)value.UserData!;

        Point at = graph.AreaChart.TranslatePoint(graph.AreaChart.GetPoint(value)!.Value + new Point(0, 2), app.Window)!.Value;
        app.Window.MouseMove(at);
        MainWindowDriver.Settle(50);
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle();
        Assert.That(app.Grid.SelectedItem, Is.SameAs(market));
    }

    [AvaloniaTest]
    public void TheMenuChangesTheRangeAndTheSeries()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        TrendGraph graph = Graph(app);

        ClickItem(app, "TrendShowAllItem");
        Assert.That((graph.Start, graph.End), Is.EqualTo((new DateTime(2026, 11, 1), DateTime.Today)), "from the first transaction");
        Assert.That(Shown(app).Values[0].Value, Is.EqualTo(3000).Within(0.001));

        ClickItem(app, "TrendYearToDateItem");
        Assert.That((graph.Start, graph.End), Is.EqualTo((DateTime.Today.AddYears(-1), DateTime.Today)));

        DateTime yearAgo = DateTime.Today.AddYears(-1);
        ClickItem(app, "TrendZoomInItem");
        Assert.That((graph.Start, graph.End), Is.EqualTo((yearAgo, yearAgo.AddMonths(6))), "one step shorter (half a year), from the same start");

        ClickItem(app, "TrendNextItem");
        Assert.That((graph.Start, graph.End), Is.EqualTo((yearAgo.AddMonths(6), yearAgo.AddMonths(12))));
        ClickItem(app, "TrendNextItem");
        Assert.That(graph.End, Is.EqualTo(DateTime.Today), "pinned to today");
        ClickItem(app, "TrendPreviousItem");
        Assert.That(graph.End, Is.EqualTo(graph.Start.AddMonths(6)));

        ClickItem(app, "TrendAddSeriesItem");
        Assert.That(graph.AreaChart.Data!.Series, Has.Count.EqualTo(2), "the range before, drawn under it");
        Assert.That(graph.AreaChart.Data.Series[^1], Is.SameAs(Shown(app)));
        ClickItem(app, "TrendRemoveSeriesItem");
        Assert.That(graph.AreaChart.Data!.Series, Has.Count.EqualTo(1));

        List<string> opened = new List<string>();
        Action<string> savedOpener = Walkabout.Utilities.InternetExplorer.Handler;
        Walkabout.Utilities.InternetExplorer.Handler = opened.Add;
        try
        {
            ClickItem(app, "TrendExportItem");
        }
        finally
        {
            Walkabout.Utilities.InternetExplorer.Handler = savedOpener;
        }
        Assert.That(opened, Has.Count.EqualTo(1));
        string[] lines = File.ReadAllLines(opened[0]);
        File.Delete(opened[0]);
        Assert.That(lines[0], Does.StartWith("Label,"));
        Assert.That(lines, Has.Length.EqualTo(Shown(app).Values.Count + 1));
    }

    [AvaloniaTest]
    public void ABrokerageAccountShowsItsMarketValue()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Brokerage");
        MainWindowDriver.Settle(500);
        Assert.That(Graph(app).Generator, Is.InstanceOf<BrokerageAccountGraphGenerator>());
        Assert.That(Shown(app).Values, Is.Not.Empty);
    }

    private void WriteMsftHistory()
    {
        Walkabout.StockQuotes.StockQuoteHistory history = new Walkabout.StockQuotes.StockQuoteHistory { Symbol = "MSFT", Name = "Microsoft" };
        for (int i = 0; i < 30; i++)
        {
            history.History.Add(new Walkabout.StockQuotes.StockQuote { Symbol = "MSFT", Date = DateTime.Today.AddDays(i - 29), Close = 400 + i });
        }
        string folder = Path.Combine(Path.GetDirectoryName(this.file.Path)!, "StockQuotes");
        Directory.CreateDirectory(folder);
        history.Save(folder);
    }

    [AvaloniaTest]
    public void ASecurityShowsItsPriceHistoryInTheStockTab()
    {
        this.WriteMsftHistory();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Assert.That(app.Get<TabItem>("TabStock").IsVisible, Is.False, "an account has no stock");

        app.OpenSection("SECURITIES");
        app.Pick<Security>("SecurityList", s => s.Symbol == "MSFT");
        MainWindowDriver.Settle(300);
        Assert.That(app.Get<TabItem>("TabStock").IsVisible, Is.True);
        Assert.That(app.Get<TabItem>("TabTrends").IsVisible, Is.True);
        TrendGraph stock = app.Window.FindControl<TrendGraph>("StockGraph")!;
        Assert.That(stock.Generator, Is.InstanceOf<SecurityGraphGenerator>());
        Assert.That(stock.SelectedSeries!.Values[^1].Value, Is.EqualTo(429).Within(0.001), "today's close");

        // the securities view shows the Stock tab only, selected
        app.ClickMenu("MenuViewSecurities");
        MainWindowDriver.Settle(300);
        Assert.That(app.Get<TabItem>("TabTrends").IsVisible, Is.False);
        Assert.That(app.Get<TabControl>("ChartTabs").SelectedItem, Is.SameAs(app.Get<TabItem>("TabStock")));
        Assert.That(stock.Generator, Is.Null, "nothing is selected yet");
        app.Get<DataGrid>("SecurityGrid").SelectedItem = app.Money.Securities.FindSymbol("MSFT", false);
        MainWindowDriver.Settle(300);
        Assert.That(stock.Generator, Is.InstanceOf<SecurityGraphGenerator>());
    }
}
