using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>The sidebar sections and the transaction views they open.</summary>
public class SidebarTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    [AvaloniaTest]
    public void ClosedAccountsShowWhenAsked()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Assert.That(app.Accounts.Items.OfType<Account>().Select(a => a.Name), Does.Not.Contain("Old Savings"));

        app.Get<CheckBox>("ShowClosedBox").IsChecked = true;
        MainWindowDriver.Settle();
        Assert.That(app.Accounts.Items.OfType<Account>().Select(a => a.Name), Does.Contain("Old Savings"));
    }

    [AvaloniaTest]
    public void OneSectionOpenAtATime()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("PAYEES");

        Expander[] sections = app.Window.GetVisualDescendants().OfType<Expander>().ToArray();
        Assert.That(sections.Where(e => e.IsExpanded).Select(e => e.Header), Is.EqualTo(new[] { "PAYEES" }));
    }

    [AvaloniaTest]
    public void CategoryShowsItsTransactionsAcrossAccounts()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("CATEGORIES");
        app.Pick<Category>("CategoryTree", c => c.Name == "Food");

        Assert.That(app.Caption, Is.EqualTo("Category: Food"));
        Assert.That(app.Rows.Select(t => t.Account.Name), Is.EquivalentTo(new[] { "Checking", "Credit Card" }), "subcategories included");
        Assert.That(app.VisibleColumns, Does.Contain("Account").And.Not.Contain("Balance"));
        Assert.That(app.IsEnabled("NewButton"), Is.False, "new transactions belong to an account");
    }

    [AvaloniaTest]
    public void CategoryFilterFindsSubcategories()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("CATEGORIES");
        app.Get<TextBox>("FilterBox").Text = "groc";
        MainWindowDriver.Settle();

        TreeView tree = app.Get<TreeView>("CategoryTree");
        Assert.That(tree.ItemsSource!.Cast<Category>().Select(c => c.Name), Is.EqualTo(new[] { "Food:Groceries" }));
    }

    [AvaloniaTest]
    public void PayeeShowsItsTransactionsAndEditsThem()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("PAYEES");
        app.Pick<Payee>("PayeeList", p => p.Name == "Market");

        Assert.That(app.Caption, Is.EqualTo("Payee: Market"));
        Assert.That(app.Rows, Has.Count.EqualTo(2));
        Transaction card = app.Rows.Single(t => t.Account.Name == "Credit Card");
        Assert.That(app.EditCell(card, "Memo", "edited from the payee view"), Is.True);
        Assert.That(app.Window.Title, Does.Contain("Edited"));
    }

    [AvaloniaTest]
    public void SecurityShowsItsInvestmentTransactions()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("SECURITIES");
        app.Pick<Security>("SecurityList", s => s.Symbol == "MSFT");

        Assert.That(app.Caption, Is.EqualTo("Security: Microsoft (MSFT)"));
        Assert.That(app.Rows.Single().InvestmentUnits, Is.EqualTo(10m));
        Assert.That(app.VisibleColumns, Does.Contain("Units").And.Contain("Account"));
    }

    [AvaloniaTest]
    public void BackToAnAccountAfterAnotherView()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.OpenSection("PAYEES");
        app.Pick<Payee>("PayeeList", p => p.Name == "Market");
        app.OpenSection("ACCOUNTS");
        app.SelectAccount("Credit Card");

        Assert.That(app.Caption, Is.EqualTo("Credit Card"));
        Assert.That(app.VisibleColumns, Does.Contain("Balance").And.Not.Contain("Account"));
        Assert.That(app.IsEnabled("NewButton"), Is.True);
    }
}
