using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>Splitting a transaction across categories, payees and transfers.</summary>
public class SplitTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    /// <summary>Selects the -120.50 groceries transaction in Checking and splits it.</summary>
    private static (MainWindowDriver App, Transaction T) SplitGroceries(string path)
    {
        MainWindowDriver app = new MainWindowDriver(path);
        app.SelectAccount("Checking");
        Transaction t = app.Rows.Single(r => r.PayeeName == "Market");
        app.Grid.SelectedItem = t;
        MainWindowDriver.Settle();
        app.Click("SplitButton");
        return (app, t);
    }

    [AvaloniaTest]
    public void SplitStartsWithOneSplitHoldingTheWholeAmount()
    {
        (MainWindowDriver app, Transaction t) = SplitGroceries(this.file.Path);

        Assert.That(t.IsSplit, Is.True);
        Assert.That(t.Category?.Name, Is.EqualTo("Split"));
        Assert.That(app.Get<Border>("SplitsPanel").IsVisible, Is.True);
        Split only = app.Splits.Single();
        Assert.That(only.Amount, Is.EqualTo(-120.50m));
        Assert.That(only.Category?.Name, Is.EqualTo("Food:Groceries"));
        Assert.That(app.Get<TextBlock>("UnassignedText").Text, Is.EqualTo("All of the amount is assigned"));
        Assert.That(app.IsEnabled("SplitButton"), Is.False);
    }

    [AvaloniaTest]
    public void DividesTheAmountAndSaves()
    {
        (MainWindowDriver app, Transaction t) = SplitGroceries(this.file.Path);

        Assert.That(app.EditSplit(app.Splits[0], "Amount", "-100"), Is.True);
        Assert.That(app.Get<TextBlock>("UnassignedText").Text, Is.EqualTo($"Unassigned: {-20.50m:N2}"));

        app.Click("AddSplitButton");
        Split second = app.Splits.Single(s => s != app.Splits[0]);
        Assert.That(second.Amount, Is.EqualTo(-20.50m), "a new split takes the unassigned remainder");
        Assert.That(app.EditSplit(second, "Category", "Utilities:Power"), Is.True);
        Assert.That(app.EditSplit(second, "Memo", "light bulbs"), Is.True);
        Assert.That(app.Get<TextBlock>("UnassignedText").Text, Is.EqualTo("All of the amount is assigned"));

        app.Click("SaveButton");
        Transaction saved = this.file.Reload().Transactions.GetAllTransactions().Single(r => r.Amount == -120.50m);
        Assert.That(saved.IsSplit, Is.True);
        Assert.That(saved.Splits.GetSplits().Select(s => (s.Category.Name, s.Amount, s.Memo)),
            Is.EquivalentTo(new[] { ("Food:Groceries", -100m, ""), ("Utilities:Power", -20.50m, "light bulbs") }));
    }

    [AvaloniaTest]
    public void SplitTransferMovesMoneyToTheOtherAccount()
    {
        (MainWindowDriver app, Transaction t) = SplitGroceries(this.file.Path);
        decimal cardBefore = app.Account("Credit Card").Balance;

        Assert.That(app.EditSplit(app.Splits[0], "Amount", "-100"), Is.True);
        app.Click("AddSplitButton");
        Split second = app.Splits.Single(s => s != app.Splits[0]);
        Assert.That(app.EditSplit(second, "Payee", "Transfer to: Credit Card"), Is.True);

        Assert.That(second.Transfer, Is.Not.Null);
        MainWindowDriver.WaitUntil(() => app.Account("Credit Card").Balance == cardBefore + 20.50m);
        Assert.That(app.Account("Credit Card").Balance, Is.EqualTo(cardBefore + 20.50m));
    }

    [AvaloniaTest]
    public void SplitPartsShowInCategoryViewsReadOnly()
    {
        (MainWindowDriver app, Transaction t) = SplitGroceries(this.file.Path);
        app.EditSplit(app.Splits[0], "Amount", "-100");
        app.Click("AddSplitButton");
        app.EditSplit(app.Splits.Single(s => s != app.Splits[0]), "Category", "Utilities:Power");

        app.OpenSection("CATEGORIES");
        app.Pick<Category>("CategoryTree", c => c.Name == "Utilities");
        Transaction part = app.Rows.Single();
        Assert.That(part.Amount, Is.EqualTo(-20.50m), "only the split's part");
        Assert.That(app.EditCell(part, "Memo", "nope"), Is.False);
        Assert.That(app.Status, Does.Contain("one part of a split"));
    }

    [AvaloniaTest]
    public void RemoveSplitsAsksAndLeavesTheTransactionUncategorized()
    {
        (MainWindowDriver app, Transaction t) = SplitGroceries(this.file.Path);

        MainWindowDriver.AnswerNextDialog("No");
        app.Click("RemoveSplitsButton");
        Assert.That(t.IsSplit, Is.True, "answered No");

        MainWindowDriver.AnswerNextDialog("Yes");
        app.Click("RemoveSplitsButton");
        Assert.That(t.IsSplit, Is.False);
        Assert.That(t.Category, Is.Null);
        Assert.That(app.Get<Border>("SplitsPanel").IsVisible, Is.False);
    }

    [AvaloniaTest]
    public void ViewingASavedSplitDoesNotMarkTheFileEdited()
    {
        (MainWindowDriver app, Transaction t) = SplitGroceries(this.file.Path);
        app.EditSplit(app.Splits[0], "Amount", "-100"); // leaves 20.50 unassigned
        app.Click("SaveButton");

        app.Grid.SelectedItem = app.Rows.First(r => r != t);
        MainWindowDriver.Settle();
        app.Grid.SelectedItem = t;
        MainWindowDriver.Settle();

        Assert.That(app.Get<TextBlock>("UnassignedText").Text, Is.EqualTo($"Unassigned: {-20.50m:N2}"));
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));
    }
}
