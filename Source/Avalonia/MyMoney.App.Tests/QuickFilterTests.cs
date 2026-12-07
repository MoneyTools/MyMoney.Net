using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MyMoney.App.Views;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>The transactions' quick filter (WPF's search box), and Edit > Find.</summary>
public class QuickFilterTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static TransactionsView View(MainWindowDriver app) => app.Get<TransactionsView>("Transactions");

    private static void Filter(MainWindowDriver app, string text)
    {
        View(app).QuickFilter = text;
        MainWindowDriver.Settle();
    }

    [AvaloniaTest]
    public void FilterNarrowsTheRowsShownAndClearingRestoresThem()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        int all = app.Rows.Count;

        Filter(app, "market");
        Assert.That(app.Rows.Select(r => r.PayeeName), Is.EqualTo(new[] { "Market" }), "case is ignored");
        Filter(app, "groceries");
        Assert.That(app.Rows.Select(r => r.PayeeName), Is.EqualTo(new[] { "Market" }), "the category matches too");
        Filter(app, "Employer or Market");
        Assert.That(app.Rows, Has.Count.EqualTo(2));

        Filter(app, "");
        Assert.That(app.Rows, Has.Count.EqualTo(all));

        Filter(app, "market");
        app.SelectAccount("Credit Card");
        Assert.That(app.Rows.Select(r => r.Amount), Is.EqualTo(new[] { -45.25m }), "the filter stays on as views change, as in WPF");
    }

    [AvaloniaTest]
    public void StarSearchesEveryAccountAndClearingReturnsToTheView()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Filter(app, "*market");
        Assert.That(app.Caption, Is.EqualTo("Search: market"));
        Assert.That(app.Rows.Select(r => r.Account.Name), Is.EquivalentTo(new[] { "Checking", "Credit Card" }));
        Assert.That(app.VisibleColumns, Does.Contain("Account"));

        Filter(app, "");
        Assert.That(app.Caption, Is.EqualTo("Checking"));
        Assert.That(View(app).Account?.Name, Is.EqualTo("Checking"));
        Assert.That(app.Rows.All(r => r.Account.Name == "Checking"), Is.True);
    }

    [AvaloniaTest]
    public void NewTransactionClearsTheFilterAndFindFocusesIt()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Filter(app, "Employer");
        app.Click("NewButton");
        Assert.That(View(app).QuickFilter, Is.Empty, "the new row must show");
        Assert.That(app.Grid.SelectedItem, Is.Not.Null);
        app.Grid.CancelEdit();

        app.ClickMenu("MenuFind");
        Assert.That(app.Get<TextBox>("QuickFilterBox").IsFocused, Is.True);
    }
}
