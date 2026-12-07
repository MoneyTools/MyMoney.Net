using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>Edit > Cleanup, and the check for dangling transfers made after a file is opened.</summary>
public class CleanupTests
{
    private SampleFile file = null!;

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static void ClickCleanup(MainWindowDriver app, string name) => app.ClickMenu(name);

    [AvaloniaTest]
    public void RemoveUnusedSecuritiesKeepsTheOnesInUse()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ClickCleanup(app, "MenuRemoveUnusedSecurities");
        Assert.That(app.Money.Securities.GetSecuritiesAsList().Select(s => s.Symbol), Is.EqualTo(new[] { "MSFT" }), "VTI is not used");
        Assert.That(app.Status, Is.EqualTo("Removed 1 unused securities"));
        app.Click("SaveButton");
        Assert.That(this.file.Reload().Securities.FindSymbol("VTI", false), Is.Null);
    }

    [AvaloniaTest]
    public void FixSplitsGivesSplitTransactionsTheSplitCategory()
    {
        long id = 0;
        this.file = new SampleFile(m =>
        {
            // a transaction with splits that lost its Split category (WPF's old bug)
            Account checking = m.Accounts.FindAccount("Checking");
            Transaction t = m.Transactions.NewTransaction(checking);
            t.Date = new DateTime(2026, 11, 25);
            t.Amount = -80m;
            t.Category = m.Categories.FindCategory("Food:Groceries");
            Split s = t.NonNullSplits.NewSplit();
            s.Amount = -80m;
            s.Category = t.Category;
            t.NonNullSplits.AddSplit(s);
            m.Transactions.AddTransaction(t);
            id = t.Id;
        });
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction broken = app.Money.Transactions.FindTransactionById(id);
        Assert.That((broken.IsSplit, broken.CategoryFullName), Is.EqualTo((true, "Food:Groceries")), "the file has the bug to fix");

        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", seen);
        ClickCleanup(app, "MenuFixSplits");
        Assert.That(seen.Single(), Does.Contain("Fixed 1 transactions"));
        Assert.That(broken.Category, Is.EqualTo(app.Money.Categories.Split));
        Assert.That(broken.Memo, Does.Contain("Had category Food:Groceries"));
        Assert.That(app.Caption, Is.EqualTo("Fixed splits"));
        Assert.That(app.Rows, Is.EqualTo(new[] { broken }));

        MainWindowDriver.AnswerNextDialog("OK", seen);
        ClickCleanup(app, "MenuFixSplits");
        Assert.That(seen.Last(), Does.Contain("Your splits are all good"));
    }

    [AvaloniaTest]
    public void CheckTransfersOffersToShowDanglingTransfers()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        // a QIF import leaves this state behind when the other side of a transfer never arrives (it is not stored,
        // so the check WPF runs after opening a file finds it only in a session that imported QIF)
        Transaction t = app.Money.Transactions.GetAllTransactions().Single(r => r.PayeeName == "Market" && r.Account.Name == "Credit Card");
        t.to = app.Money.Accounts.FindAccount("Checking");

        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", seen);
        ClickCleanup(app, "MenuCheckTransfers");
        Assert.That(seen.Single(), Does.Contain("Dangling transfers have been found"));
        Assert.That(app.Caption, Is.EqualTo("Dangling transfers"));
        Assert.That(app.Rows, Is.EqualTo(new[] { t }));

        MainWindowDriver.AnswerNextDialog("Cancel", seen);
        app.SelectAccount("Checking");
        ClickCleanup(app, "MenuCheckTransfers");
        Assert.That(seen, Has.Count.EqualTo(2));
        Assert.That(app.Caption, Is.EqualTo("Checking"), "Cancel leaves the view");
    }

    [AvaloniaTest]
    public void CheckTransfersOnAGoodFileSaysSo()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ClickCleanup(app, "MenuCheckTransfers");
        Assert.That(app.Status, Is.EqualTo("No dangling transfers"));
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"), "checking a good file changes nothing");
    }

    [AvaloniaTest]
    public void DuplicatesEnvironmentAndFrequencies()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", seen);
        ClickCleanup(app, "MenuRemoveDuplicatePayees");
        MainWindowDriver.AnswerNextDialog("OK", seen);
        ClickCleanup(app, "MenuRemoveDuplicateSecurities");
        MainWindowDriver.AnswerNextDialog("OK", seen);
        ClickCleanup(app, "MenuEnvironment");
        Assert.That(seen, Is.EqualTo(new[] { "Removed 0 duplicate payees", "Removed 0 duplicate securities", "Click Details to see process environment variables..." }));

        Category groceries = app.Money.Categories.FindCategory("Food:Groceries");
        groceries.Frequency = Walkabout.Data.CalendarRange.Monthly;
        ClickCleanup(app, "MenuResetCategoryFrequencies");
        Assert.That(groceries.Frequency, Is.EqualTo(Walkabout.Data.CalendarRange.None));
    }
}
