using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>Renaming payees from the payee list's context menu.</summary>
public class RenamePayeeTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static void Rename(MainWindowDriver app, string payee, Action<Window> fill)
    {
        app.OpenSection("PAYEES");
        ListBox list = app.Get<ListBox>("PayeeList");
        list.SelectedItem = list.Items.OfType<Payee>().Single(p => p.Name == payee);
        MainWindowDriver.Settle();
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: fill);
        list.ContextMenu!.Items.OfType<MenuItem>().Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();
    }

    private static T Field<T>(Window dialog, string name) where T : Control
        => dialog.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaTest]
    public void RenamingMovesTransactionsToTheNewPayee()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Rename(app, "Market", dialog => Field<AutoCompleteBox>(dialog, "ToBox").Text = "Corner Market");

        Assert.That(app.Caption, Is.EqualTo("Payee: Corner Market"));
        Assert.That(app.Rows.Count, Is.EqualTo(2), "both grocery transactions");
        app.Click("SaveButton");
        MoneyData reloaded = this.file.Reload();
        Assert.That(reloaded.Payees.FindPayee("Market", false), Is.Null.Or.Property("IsDeleted").True);
        Assert.That(reloaded.Aliases.GetAliases(), Is.Empty, "not an ongoing rename");
    }

    [AvaloniaTest]
    public void AnOngoingRenameKeepsAnAlias()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Rename(app, "Market", dialog =>
        {
            Field<AutoCompleteBox>(dialog, "ToBox").Text = "Groceries Inc";
            Field<CheckBox>(dialog, "AutoBox").IsChecked = true;
        });
        app.Click("SaveButton");

        Alias alias = this.file.Reload().Aliases.GetAliases().Single();
        Assert.That(alias.Pattern, Is.EqualTo("Market"));
        Assert.That(alias.Payee.Name, Is.EqualTo("Groceries Inc"));
    }

    [AvaloniaTest]
    public void MergingIntoAnExistingPayee()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Rename(app, "Market", dialog => Field<AutoCompleteBox>(dialog, "ToBox").Text = "Broker");
        Assert.That(app.Caption, Is.EqualTo("Payee: Broker"));
        Assert.That(app.Rows.Count, Is.EqualTo(3), "the broker's buy and the two grocery transactions");
    }
}
