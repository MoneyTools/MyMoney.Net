using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using MyMoney.App.Charts;
using MyMoney.App.Views;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>The Incomes and Expenses tabs (WPF's CategoryChart) and the category filter they set.</summary>
public class CategoryChartTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        // a split: 60.00 groceries, 30.00 power, and 10.00 left unassigned
        Account checking = m.Accounts.FindAccount("Checking");
        Transaction t = m.Transactions.NewTransaction(checking);
        t.Date = new DateTime(2026, 11, 10);
        t.Payee = m.Payees.FindPayee("Superstore", true);
        t.Amount = -100m;
        m.Transactions.AddTransaction(t);
        Split groceries = t.NonNullSplits.AddSplit();
        groceries.Category = m.Categories.FindCategory("Food:Groceries");
        groceries.Amount = -60m;
        Split power = t.NonNullSplits.AddSplit();
        power.Category = m.Categories.FindCategory("Utilities:Power");
        power.Amount = -30m;
    });

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static CategoryChart Show(MainWindowDriver app, string tab, string chart)
    {
        app.Get<TabControl>("ChartTabs").SelectedItem = app.Get<TabItem>(tab);
        MainWindowDriver.Settle();
        return app.Window.FindControl<CategoryChart>(chart)!;
    }

    private static (string Name, double Total)[] Slices(CategoryChart chart) => chart.Slices.Select(v => (v.Label, Math.Round(v.Value, 2))).ToArray();

    [AvaloniaTest]
    public void AnAccountsExpensesAndIncomesByTopCategory()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        CategoryChart expenses = Show(app, "TabExpenses", "PieChartExpenses");
        Assert.That(Slices(expenses), Is.EqualTo(new[] { ("Food", -180.5), ("Utilities", -30.0), ("Unassigned", -10.0) }),
            "largest first; the transfer is left out");
        Assert.That(expenses.Total, Is.EqualTo(-220.50m));
        Assert.That(expenses.PieChart.GetSlices(), Has.Count.EqualTo(3));

        CategoryChart incomes = Show(app, "TabIncomes", "PieChartIncomes");
        Assert.That(Slices(incomes), Is.EqualTo(new[] { ("Salary", 3000.0), ("Unassigned", -10.0) }), "WPF counts what has no category in both");

        Assert.That(app.Window.Title, Does.Not.Contain("Edited"), "drawing the charts doesn't change the categories");
    }

    [AvaloniaTest]
    public void ACategoryShowsItsSubcategories()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("CATEGORIES");
        app.Get<TreeView>("CategoryTree").SelectedItem = app.Money.Categories.FindCategory("Food");
        MainWindowDriver.Settle();
        CategoryChart expenses = Show(app, "TabExpenses", "PieChartExpenses");
        Assert.That(expenses.CategoryFilter?.Name, Is.EqualTo("Food"));
        Assert.That(Slices(expenses), Is.EqualTo(new[] { ("Food:Groceries", -225.75) }), "both groceries and the split's part, in both accounts (named in full, as in WPF)");

        // a subcategory compares with its parent's other subcategories
        app.Get<TreeView>("CategoryTree").SelectedItem = app.Money.Categories.FindCategory("Utilities:Power");
        MainWindowDriver.Settle();
        Assert.That(expenses.CategoryFilter?.Name, Is.EqualTo("Utilities"));
        Assert.That(Slices(expenses), Is.EqualTo(new[] { ("Utilities:Power", -30.0) }));
    }

    [AvaloniaTest]
    public void ClickingASliceShowsOnlyItsCategory()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        TransactionsView view = app.Get<TransactionsView>("Transactions");
        app.SelectAccount("Checking");
        CategoryChart expenses = Show(app, "TabExpenses", "PieChartExpenses");

        ChartDataValue food = expenses.Slices.Single(v => v.Label == "Food");
        Point at = expenses.PieChart.TranslatePoint(expenses.PieChart.GetSliceCenter(food)!.Value, app.Window)!.Value;
        app.Window.MouseMove(at);
        MainWindowDriver.Settle(50);
        Assert.That(expenses.PieChart.Hovered, Is.SameAs(food));
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle();

        Assert.That(view.CategoryFilter?.Category?.Name, Is.EqualTo("Food"));
        Assert.That(app.Rows.Select(r => (r.Payee?.Name, r.Amount)), Is.EquivalentTo(new[] { ((string?)"Market", -120.50m), ("Superstore", -60m) }),
            "the split's groceries part shows as a row of its own");
        Assert.That(app.Get<Button>("CategoryFilterButton").IsVisible, Is.True);

        app.Click("CategoryFilterButton");
        Assert.That(view.CategoryFilter, Is.Null);
        Assert.That(app.Rows, Has.Count.EqualTo(4));
    }

    [AvaloniaTest]
    public void UnassignedShowsTheRowsWithoutACategory()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        TransactionsView view = app.Get<TransactionsView>("Transactions");
        app.SelectAccount("Credit Card");
        Transaction market = app.Rows.Single(r => r.Payee?.Name == "Market");
        market.Category = null;
        MainWindowDriver.Settle();
        CategoryChart expenses = Show(app, "TabExpenses", "PieChartExpenses");
        Assert.That(Slices(expenses), Is.EqualTo(new[] { ("Unassigned", -45.25) }), "redrawn after the edit");

        Button unassigned = expenses.GetVisualDescendantsOfType<Button>().Single(b => (string?)b.Content == "Unassigned");
        unassigned.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.Settle();
        Assert.That(view.CategoryFilter, Is.EqualTo(((Category?)null, "Unassigned")));
        Assert.That(app.Rows, Is.EqualTo(new[] { market }));
    }

    [AvaloniaTest]
    public void TheLegendLeavesACategoryOut()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        CategoryChart expenses = Show(app, "TabExpenses", "PieChartExpenses");
        CheckBox utilities = expenses.GetVisualDescendantsOfType<DockPanel>().Single(r => (r.Tag as ChartDataValue)?.Label == "Utilities")
            .Children.OfType<CheckBox>().Single();
        utilities.IsChecked = false;
        MainWindowDriver.Settle();
        Assert.That(expenses.Total, Is.EqualTo(-190.50m));
        Assert.That(expenses.PieChart.GetSlices().Select(s => s.Value.Label), Is.EqualTo(new[] { "Food", "Unassigned" }));
    }
}

internal static class VisualExtensions
{
    public static IEnumerable<T> GetVisualDescendantsOfType<T>(this Visual visual) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(visual).OfType<T>();
}
