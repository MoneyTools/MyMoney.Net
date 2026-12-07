using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using MyMoney.App.Views;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>Back and Forward (WPF's view history).</summary>
public class NavigationTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    /// <summary>Checking with Market selected, then the Food category, then the payee Employer.</summary>
    private static MainWindowDriver ThreeViews(string path, out Transaction market)
    {
        MainWindowDriver app = new MainWindowDriver(path);
        app.SelectAccount("Checking");
        market = app.Rows.Single(r => r.Payee?.Name == "Market");
        app.Grid.SelectedItem = market;
        MainWindowDriver.Settle();
        app.OpenSection("CATEGORIES");
        app.Get<TreeView>("CategoryTree").SelectedItem = app.Money.Categories.FindCategory("Food");
        MainWindowDriver.Settle();
        app.OpenSection("PAYEES");
        app.Pick<Payee>("PayeeList", p => p.Name == "Employer");
        Assert.That(app.Caption, Is.EqualTo("Payee: Employer"));
        return app;
    }

    [AvaloniaTest]
    public void BackAndForwardReturnToTheViewsAndTheirRows()
    {
        MainWindowDriver app = ThreeViews(this.file.Path, out Transaction market);
        Assert.That(app.Window.HistoryDepth, Is.EqualTo((2, 0)));
        Assert.That(app.IsEnabled("NavigateBackButton"), Is.True);
        Assert.That(app.IsEnabled("NavigateForwardButton"), Is.False);

        app.Click("NavigateBackButton");
        Assert.That(app.Caption, Is.EqualTo("Category: Food"));
        app.Click("NavigateBackButton");
        Assert.That(app.Caption, Is.EqualTo("Checking"));
        Assert.That(app.Grid.SelectedItem, Is.SameAs(market), "the row selected when the view was left");
        Assert.That(app.Accounts.SelectedItem, Is.SameAs(app.Account("Checking")), "the sidebar follows");
        Assert.That(app.IsEnabled("NavigateBackButton"), Is.False);

        app.Click("NavigateForwardButton");
        Assert.That(app.Caption, Is.EqualTo("Category: Food"));
        app.Click("NavigateForwardButton");
        Assert.That(app.Caption, Is.EqualTo("Payee: Employer"));
        Assert.That(app.IsEnabled("NavigateForwardButton"), Is.False);
    }

    [AvaloniaTest]
    public void AnotherViewAfterBackForgetsForward()
    {
        MainWindowDriver app = ThreeViews(this.file.Path, out _);
        app.Click("NavigateBackButton");
        app.Click("NavigateBackButton");
        app.SelectAccount("Credit Card");
        Assert.That(app.Window.HistoryDepth, Is.EqualTo((1, 0)));
        app.Click("NavigateBackButton");
        Assert.That(app.Caption, Is.EqualTo("Checking"));
    }

    [AvaloniaTest]
    public void BackFromAReportReturnsToTheViewItReplaced()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.ClickMenu("MenuReportsNetWorth");
        MainWindowDriver.Settle();
        Assert.That(app.Get<TransactionsView>("Transactions").IsVisible, Is.False);
        Assert.That(app.IsEnabled("NavigateBackButton"), Is.True);

        app.Click("NavigateBackButton");
        Assert.That(app.Get<TransactionsView>("Transactions").IsVisible, Is.True);
        Assert.That(app.Caption, Is.EqualTo("Checking"));
    }

    [AvaloniaTest]
    public void PanesAndKeysAndTheMouse()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.ClickMenu("MenuViewSecurities");
        Assert.That(app.Get<SecuritiesView>("SecuritiesPane").IsVisible, Is.True);

        app.Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        MainWindowDriver.Settle();
        Assert.That(app.Caption, Is.EqualTo("Checking"));
        Assert.That(app.Get<SecuritiesView>("SecuritiesPane").IsVisible, Is.False);

        app.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Alt);
        MainWindowDriver.Settle();
        Assert.That(app.Get<SecuritiesView>("SecuritiesPane").IsVisible, Is.True);

        app.Window.MouseDown(new Avalonia.Point(600, 300), MouseButton.XButton1);
        app.Window.MouseUp(new Avalonia.Point(600, 300), MouseButton.XButton1);
        MainWindowDriver.Settle();
        Assert.That(app.Caption, Is.EqualTo("Checking"));
        Assert.That(app.Transactions().IsVisible, Is.True);
    }

    [AvaloniaTest]
    public void FiltersAndLoansKeepTheirPlace()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.Get<TransactionsView>("Transactions").QuickFilter = "Market";
        MainWindowDriver.Settle();
        Assert.That(app.Window.HistoryDepth, Is.EqualTo((0, 0)), "a filter is the same view");

        app.SelectAccount("Mortgage");
        Assert.That(app.Get<LoansView>("LoansPane").IsVisible, Is.True);
        app.SelectAccount("Credit Card");
        app.Click("NavigateBackButton");
        Assert.That(app.Get<LoansView>("LoansPane").IsVisible, Is.True);
        Assert.That(app.Get<LoansView>("LoansPane").Account?.Name, Is.EqualTo("Mortgage"));
        app.Click("NavigateBackButton");
        Assert.That(app.Caption, Is.EqualTo("Checking"));
    }
}

internal static class NavigationDriverExtensions
{
    public static TransactionsView Transactions(this MainWindowDriver app) => app.Get<TransactionsView>("Transactions");
}
