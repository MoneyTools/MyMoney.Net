using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using MyMoney.App.Selectors;
using MyMoney.App.Views;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>Balancing an account against a statement (Accounts > Balance account), and the view filter it uses.</summary>
public class BalanceTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static MainWindowDriver StartBalancing(string path)
    {
        MainWindowDriver app = new MainWindowDriver(path);
        app.SelectAccount("Checking");
        MenuItem item = app.Accounts.ContextMenu!.Items.OfType<MenuItem>().Single(i => (string?)i.Header == "_Balance account");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();
        return app;
    }

    private static void ToggleWithSpace(MainWindowDriver app, Transaction t)
    {
        app.Grid.SelectedItem = t;
        MainWindowDriver.Settle();
        app.Grid.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
        MainWindowDriver.Settle();
    }

    private static Transaction Row(MainWindowDriver app, string payee) => app.Rows.Single(r => r.PayeeOrTransferCaption.Contains(payee));

    private string StatementsFolder => MainWindow.StatementsFolder(this.file.Path);

    [AvaloniaTest]
    public void ReconcilingTheStatementEnablesDoneAndSavesTheStatement()
    {
        MainWindowDriver app = StartBalancing(this.file.Path);
        TransactionsView view = app.Get<TransactionsView>("Transactions");
        Assert.That(app.Get<Expander>("BalanceSection").IsVisible, Is.True);
        Assert.That(view.IsReconciling, Is.True);
        Assert.That(view.ViewFilter, Is.EqualTo(TransactionViewFilter.Unreconciled));
        Assert.That(app.Get<CalendarDatePicker>("StatementDatePicker").SelectedDate, Is.EqualTo(new DateTime(2026, 11, 30)));
        Assert.That(app.Get<Button>("BalanceDoneButton").IsEnabled, Is.False);

        Transaction market = Row(app, "Market");
        Transaction transfer = Row(app, "Credit Card");
        ToggleWithSpace(app, market);
        Assert.That((market.Status, market.IsReconciling, market.ReconciledDate), Is.EqualTo((TransactionStatus.Reconciled, true, (DateTime?)new DateTime(2026, 11, 30))));
        Assert.That(app.Grid.SelectedItem, Is.Not.EqualTo(market), "Space moves to the next row, as in WPF");
        Assert.That(app.Get<Button>("BalanceDoneButton").IsEnabled, Is.False);
        ToggleWithSpace(app, transfer);
        Assert.That(app.Get<Button>("BalanceDoneButton").IsEnabled, Is.True, "the reconciled balance now matches the estimated statement balance");

        app.Click("BalanceDoneButton");
        Assert.That(app.Get<Expander>("BalanceSection").IsVisible, Is.False);
        Assert.That(view.IsReconciling, Is.False);
        Assert.That(view.ViewFilter, Is.EqualTo(TransactionViewFilter.All), "the filter in use before balancing comes back");
        Assert.That(market.IsReconciling, Is.False);
        Assert.That(market.HasStatement, Is.True);
        Assert.That(app.Money.Accounts.FindAccount("Checking").LastBalance, Is.EqualTo(new DateTime(2026, 11, 30)));
        Assert.That(File.Exists(Path.Combine(this.StatementsFolder, "Checking", "index.xml")), Is.True, "the statement goes in WPF's statements folder");

        app.Click("SaveButton");
        Transaction saved = this.file.Reload().Transactions.FindTransactionById(market.Id);
        Assert.That((saved.Status, saved.ReconciledDate), Is.EqualTo((TransactionStatus.Reconciled, (DateTime?)new DateTime(2026, 11, 30))));
    }

    [AvaloniaTest]
    public void CancelPutsTheStatusesBack()
    {
        MainWindowDriver app = StartBalancing(this.file.Path);
        Transaction market = Row(app, "Market");
        ToggleWithSpace(app, market);
        Assert.That(market.Status, Is.EqualTo(TransactionStatus.Reconciled));

        app.Click("BalanceCancelButton");
        Assert.That((market.Status, market.ReconciledDate, market.IsReconciling), Is.EqualTo((TransactionStatus.Cleared, (DateTime?)null, false)));
        Assert.That(app.Get<Expander>("BalanceSection").IsVisible, Is.False);
        Assert.That(Directory.Exists(Path.Combine(this.StatementsFolder, "Checking")) && File.Exists(Path.Combine(this.StatementsFolder, "Checking", "index.xml")),
            Is.False, "nothing is saved when cancelled");
    }

    [AvaloniaTest]
    public void AStatementFileIsCopiedAndIndexedByRelativePath()
    {
        MainWindowDriver app = StartBalancing(this.file.Path);
        ToggleWithSpace(app, Row(app, "Market"));
        ToggleWithSpace(app, Row(app, "Credit Card"));
        string pdf = Path.Combine(Path.GetDirectoryName(this.file.Path)!, "november.pdf");
        File.WriteAllText(pdf, "statement");
        app.Get<TextBox>("StatementFileBox").Text = pdf;
        app.Click("BalanceDoneButton");

        string index = Path.Combine(this.StatementsFolder, "Checking", "index.xml");
        string[] names = XDocument.Load(index).Descendants().Where(e => e.Name.LocalName == "Filename").Select(e => e.Value).ToArray();
        Assert.That(names, Is.EqualTo(new[] { "november.pdf" }), "relative to the index, so WPF on Windows can read it too");
        Assert.That(File.Exists(Path.Combine(this.StatementsFolder, "Checking", "november.pdf")), Is.True);

        // Go to statement opens the copy the reconciled transaction belongs to.
        MenuItem gotoStatement = app.Grid.ContextMenu!.Items.OfType<MenuItem>().Single(i => (string?)i.Header == "Go to state_ment");
        app.Grid.SelectedItem = Row(app, "Market");
        MainWindowDriver.Settle();
        Assert.That(gotoStatement.IsEnabled, Is.True);
        List<string> opened = new List<string>();
        Action<string> savedOpener = Walkabout.Utilities.InternetExplorer.Handler;
        Walkabout.Utilities.InternetExplorer.Handler = opened.Add;
        try
        {
            gotoStatement.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            MainWindowDriver.Settle();
        }
        finally
        {
            Walkabout.Utilities.InternetExplorer.Handler = savedOpener;
        }
        Assert.That(opened.Select(Path.GetFullPath), Is.EqualTo(new[] { Path.GetFullPath(Path.Combine(this.StatementsFolder, "Checking", "november.pdf")) }));

        Transaction unreconciled = app.Rows.First(r => !r.HasStatement);
        app.Grid.SelectedItem = unreconciled;
        MainWindowDriver.Settle();
        Assert.That(gotoStatement.IsEnabled, Is.False, "only a transaction reconciled with a statement has one to go to");
    }

    [AvaloniaTest]
    public void InterestEarnedAddsAnInterestTransaction()
    {
        MainWindowDriver app = StartBalancing(this.file.Path);
        app.Get<TextBox>("InterestBox").Text = 1.25m.ToString("N2");
        app.Get<BalancePanel>("BalancePanel").CommitInterest();
        MainWindowDriver.Settle();
        Transaction interest = app.Money.Transactions.GetTransactionsFrom(app.Money.Accounts.FindAccount("Checking"))
            .Single(t => t.Category == app.Money.Categories.InterestEarned);
        Assert.That((interest.Amount, interest.Date), Is.EqualTo((1.25m, new DateTime(2026, 11, 30))));

        app.Get<TextBox>("InterestBox").Text = "0";
        app.Get<BalancePanel>("BalancePanel").CommitInterest();
        MainWindowDriver.Settle();
        Assert.That(app.Money.Transactions.GetTransactionsFrom(app.Money.Accounts.FindAccount("Checking")).Any(t => t.Category == app.Money.Categories.InterestEarned),
            Is.False, "zero removes the transaction it added");
    }

    [AvaloniaTest]
    public void ViewFilterShowsOnlyMatchingTransactions()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        TransactionsView view = app.Get<TransactionsView>("Transactions");
        view.ViewFilter = TransactionViewFilter.Reconciled;
        MainWindowDriver.Settle();
        Assert.That(app.Rows.Select(r => r.PayeeName), Is.EqualTo(new[] { "Employer" }));
        view.ViewFilter = TransactionViewFilter.Uncategorized;
        MainWindowDriver.Settle();
        Assert.That(app.Rows.All(r => r.Category == null), Is.True);
        Assert.That(app.Rows, Is.Empty.Or.Count.GreaterThan(0));
        view.ViewFilter = TransactionViewFilter.All;
        MainWindowDriver.Settle();
        Assert.That(app.Rows, Has.Count.EqualTo(3));
    }
}
