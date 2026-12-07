using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Views;
using Walkabout.Data;
using Walkabout.Utilities;

namespace MyMoney.App.Tests;

/// <summary>The transactions grid's context menu and its WPF shortcuts.</summary>
public class TransactionsMenuTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        // two halves of a transfer entered separately, for Go to related transaction to find
        Account checking = m.Accounts.FindAccount("Checking");
        Account card = m.Accounts.FindAccount("Credit Card");
        foreach ((Account a, string date, decimal amount) in new[] { (checking, "2026-11-10", -200m), (card, "2026-11-12", 200m) })
        {
            Transaction t = m.Transactions.NewTransaction(a);
            t.Date = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture);
            t.Payee = m.Payees.FindPayee(a == checking ? "Card payment" : "Payment received", true);
            t.Amount = amount;
            m.Transactions.AddTransaction(t);
        }
    });

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static MenuItem Item(MainWindowDriver app, string header, DataGrid? grid = null)
        => (grid ?? app.Grid).ContextMenu!.Items.OfType<MenuItem>().Single(i => (string?)i.Header == header);

    private static void ClickItem(MainWindowDriver app, string header, DataGrid? grid = null)
    {
        MenuItem item = Item(app, header, grid);
        Assert.That(item.IsEnabled, Is.True, $"{header} is disabled");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();
    }

    private static void Press(MainWindowDriver app, Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        app.Grid.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
        MainWindowDriver.Settle();
    }

    private static Transaction Select(MainWindowDriver app, string account, Func<Transaction, bool> pick)
    {
        app.SelectAccount(account);
        Transaction t = app.Rows.Single(pick);
        app.Grid.SelectedItem = t;
        MainWindowDriver.Settle();
        return t;
    }

    private static T Field<T>(Window dialog, string name) where T : Control
        => dialog.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private TransactionsView View(MainWindowDriver app) => app.Get<TransactionsView>("Transactions");

    [AvaloniaTest]
    public void AcceptAndVoidToggleAndAreSaved()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction t = Select(app, "Checking", r => r.PayeeName == "Market");

        ClickItem(app, "Toggle _Accept");
        Assert.That(t.Unaccepted, Is.True);
        Press(app, Key.Space, KeyModifiers.Control);
        Assert.That(t.Unaccepted, Is.False, "Ctrl+Space toggles back");
        ClickItem(app, "Toggle _Accept");

        ClickItem(app, "Toggle _Void");
        Assert.That(t.Status, Is.EqualTo(TransactionStatus.Void));
        app.Click("SaveButton");
        Transaction saved = this.file.Reload().Transactions.FindTransactionById(t.Id);
        Assert.That((saved.Unaccepted, saved.Status), Is.EqualTo((true, TransactionStatus.Void)));

        ClickItem(app, "Toggle _Void");
        Assert.That(t.Status, Is.EqualTo(TransactionStatus.None), "voiding again clears the status, as in WPF");

        Select(app, "Checking", r => r.PayeeName == "Employer");
        Assert.That(Item(app, "Toggle _Void").IsEnabled, Is.False, "a reconciled transaction cannot be voided");
    }

    [AvaloniaTest]
    public void AcceptAllAcceptsEveryRowShown()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        foreach (Transaction r in app.Rows)
        {
            r.Unaccepted = true;
        }
        app.Grid.SelectedItem = null;
        MainWindowDriver.Settle();
        ClickItem(app, "Accept All");
        Assert.That(app.Rows.Count(r => r.Unaccepted), Is.EqualTo(0));
        Assert.That(app.Money.Transactions.GetTransactionsFrom(app.Money.Accounts.FindAccount("Credit Card")).Count(t => t.Unaccepted), Is.EqualTo(0),
            "other accounts are not touched (none were unaccepted)");
    }

    [AvaloniaTest]
    public void ViewByCategoryPayeeAndAccountKeepTheTransactionSelected()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction t = Select(app, "Checking", r => r.PayeeName == "Market");
        TransactionsView view = this.View(app);

        Press(app, Key.F7);
        Assert.That(view.Subject, Is.EqualTo(t.Category));
        Assert.That(app.Grid.SelectedItem, Is.EqualTo(t));
        Assert.That(app.Get<Expander>("CategoriesSection").IsExpanded, Is.True);

        Press(app, Key.F6);
        Assert.That(view.Subject, Is.EqualTo(t.Payee));
        Assert.That(app.Grid.SelectedItem, Is.EqualTo(t));
        Assert.That(app.Rows.Count, Is.EqualTo(2), "both Market transactions");

        Press(app, Key.F8);
        Assert.That(view.Account?.Name, Is.EqualTo("Checking"));
        Assert.That(app.Accounts.SelectedItem, Is.EqualTo(t.Account), "the sidebar follows");
        Assert.That(app.Grid.SelectedItem, Is.EqualTo(t));
        Assert.That(Item(app, "V_iew Transactions by Account").IsEnabled, Is.False, "already in its account");
    }

    [AvaloniaTest]
    public void BySecurityAndViewSecurity()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction deposit = Select(app, "Brokerage", r => r.PayeeName == "Deposit");
        Assert.That(Item(app, "View Transactions by S_ecurity").IsEnabled, Is.False);
        Transaction buy = Select(app, "Brokerage", r => r.InvestmentType == InvestmentType.Buy);

        Press(app, Key.F5);
        Assert.That(this.View(app).Subject, Is.EqualTo(buy.InvestmentSecurity));
        Assert.That(app.Grid.SelectedItem, Is.EqualTo(buy));

        ClickItem(app, "View _Security");
        SecuritiesView securities = app.Get<SecuritiesView>("SecuritiesPane");
        Assert.That(securities.IsVisible, Is.True);
        Assert.That(securities.Selected, Is.EqualTo(buy.InvestmentSecurity));
    }

    [AvaloniaTest]
    public void GotoRelatedFollowsATransfer()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction t = Select(app, "Checking", r => r.Transfer != null);
        Press(app, Key.F12);
        Assert.That(this.View(app).Account?.Name, Is.EqualTo("Credit Card"));
        Assert.That(app.Grid.SelectedItem, Is.EqualTo(t.Transfer.Transaction));
        Assert.That(app.Accounts.SelectedItem, Is.EqualTo(t.Transfer.Transaction.Account));
    }

    [AvaloniaTest]
    public void GotoRelatedOffersToJoinAMatchIntoATransfer()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction t = Select(app, "Checking", r => r.PayeeName == "Card payment");
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("Yes", seen);
        Press(app, Key.F12);

        Assert.That(seen.Single(), Does.Contain("Credit Card").And.Contain("Merge into a transfer"));
        Assert.That(t.Transfer?.Transaction.Account.Name, Is.EqualTo("Credit Card"));
        Assert.That(t.Transfer?.Transaction.Amount, Is.EqualTo(200m));
        Assert.That(t.Memo, Is.EqualTo("Card payment>Payment received"), "the payees are kept in the memos, as in WPF");
        app.Click("SaveButton");
        Transaction saved = this.file.Reload().Transactions.FindTransactionById(t.Id);
        Assert.That(saved.Transfer?.Transaction.Account.Name, Is.EqualTo("Credit Card"));
    }

    [AvaloniaTest]
    public void GotoRelatedWithNoMatchCanWidenTheSearch()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Select(app, "Checking", r => r.PayeeName == "Market");
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("Yes", seen);
        MainWindowDriver.AnswerNextDialog("No", seen);
        Press(app, Key.F12);
        Assert.That(seen, Has.Count.EqualTo(2));
        Assert.That(seen[0], Does.Contain("± 10 days"));
        Assert.That(seen[1], Does.Contain("± 20 days"));
    }

    [AvaloniaTest]
    public void MoveTakesTheTransactionToAnotherAccount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction t = Select(app, "Credit Card", r => r.PayeeName == "Market");
        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: dialog =>
        {
            ListBox list = Field<ListBox>(dialog, "AccountChoices");
            list.SelectedItem = list.Items.OfType<Account>().Single(a => a.Name == "Checking");
        });
        ClickItem(app, "Move…");

        Assert.That(t.Account.Name, Is.EqualTo("Checking"));
        Assert.That(app.Rows, Does.Not.Contain(t));
        app.Click("SaveButton");
        Assert.That(this.file.Reload().Transactions.FindTransactionById(t.Id).Account.Name, Is.EqualTo("Checking"));

        Transaction reconciled = Select(app, "Checking", r => r.PayeeName == "Employer");
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", seen);
        ClickItem(app, "Move…");
        Assert.That(seen.Single(), Does.Contain("Cannot move a reconciled transaction"));
        Assert.That(reconciled.Account.Name, Is.EqualTo("Checking"));
    }

    [AvaloniaTest]
    public void RecategorizeAllChangesEveryRowShown()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("PAYEES");
        app.Pick<Payee>("PayeeList", p => p.Name == "Market");
        Assert.That(app.Rows, Has.Count.EqualTo(2));
        string? from = null;
        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: dialog =>
        {
            from = Field<TextBlock>(dialog, "FromCategoryText").Text;
            Field<AutoCompleteBox>(dialog, "ToCategoryBox").Text = "Utilities:Power";
        });
        ClickItem(app, "Recategori_ze all…");

        Assert.That(from, Is.EqualTo("Food:Groceries"));
        Assert.That(app.Rows.Select(r => r.CategoryFullName), Is.All.EqualTo("Utilities:Power"));
        app.Click("SaveButton");
        Assert.That(this.file.Reload().Transactions.GetAllTransactions().Where(r => r.PayeeName == "Market").Select(r => r.CategoryFullName),
            Is.All.EqualTo("Utilities:Power"));
    }

    [AvaloniaTest]
    public void SetTaxDateIsSavedAndClearedBySettingTheTransactionDate()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction t = Select(app, "Checking", r => r.PayeeName == "Market");
        DateTime taxDate = new DateTime(2027, 1, 15);
        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: dialog => Field<CalendarDatePicker>(dialog, "DateBox").SelectedDate = taxDate);
        ClickItem(app, "Set _Tax Date…");
        app.Click("SaveButton");
        Assert.That(this.file.Reload().TransactionExtras.FindByTransaction(t.Id)?.TaxDate, Is.EqualTo(taxDate));

        DateTime? shown = null;
        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: dialog =>
        {
            shown = Field<CalendarDatePicker>(dialog, "DateBox").SelectedDate;
            Field<CalendarDatePicker>(dialog, "DateBox").SelectedDate = t.Date;
        });
        ClickItem(app, "Set _Tax Date…");
        Assert.That(shown, Is.EqualTo(taxDate), "the dialog starts at the tax date");
        app.Click("SaveButton");
        Assert.That(this.file.Reload().TransactionExtras.FindByTransaction(t.Id), Is.Null, "an empty extra is removed");
    }

    [AvaloniaTest]
    public void ExportWritesTheRowsShownAndOpensTheFile()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        string path = Path.Combine(Path.GetDirectoryName(this.file.Path)!, "export.csv");
        List<string> opened = [];
        string? filter = null;
        Func<Microsoft.Win32.SaveFileDialog, string> savedPicker = Microsoft.Win32.SaveFileDialog.Handler;
        Action<string> savedOpener = InternetExplorer.Handler;
        Microsoft.Win32.SaveFileDialog.Handler = d => { filter = d.Filter; return path; };
        InternetExplorer.Handler = opened.Add;
        try
        {
            ClickItem(app, "Export…");
        }
        finally
        {
            Microsoft.Win32.SaveFileDialog.Handler = savedPicker;
            InternetExplorer.Handler = savedOpener;
        }
        Assert.That(filter, Does.Contain("*.csv"));
        Assert.That(opened, Is.EqualTo(new[] { path }));
        string[] lines = File.ReadAllLines(path);
        Assert.That(lines.Length, Is.EqualTo(app.Rows.Count + 1), "a header and one line per row");
        Assert.That(lines.Any(l => l.Contains("Market")), Is.True);
    }

    [AvaloniaTest]
    public void LookupPayeeSearchesTheWeb()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Select(app, "Checking", r => r.PayeeName == "Card payment");
        List<string> opened = [];
        Action<string> saved = InternetExplorer.Handler;
        InternetExplorer.Handler = opened.Add;
        try
        {
            Press(app, Key.F3);
        }
        finally
        {
            InternetExplorer.Handler = saved;
        }
        Assert.That(opened.Single(), Does.StartWith("https://www.bing.com/search?q=").And.EndWith("Card%20payment"));
    }

    [AvaloniaTest]
    public void RenamePayeeStaysInTheAccount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction t = Select(app, "Checking", r => r.PayeeName == "Market");
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog => Field<AutoCompleteBox>(dialog, "ToBox").Text = "Supermarket");
        ClickItem(app, "_Rename Payee…");
        Assert.That(t.PayeeName, Is.EqualTo("Supermarket"));
        Assert.That(this.View(app).Account?.Name, Is.EqualTo("Checking"));
    }

    [AvaloniaTest]
    public void SplitsCanBeCopiedToAnotherTransaction()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Transaction source = Select(app, "Checking", r => r.PayeeName == "Market");
        ClickItem(app, "_Splits…");
        app.Click("AddSplitButton");
        app.SplitGrid.CommitEdit();
        Assert.That(app.Splits, Has.Count.EqualTo(2));
        ClickItem(app, "_Copy All Splits", app.SplitGrid);

        Transaction target = Select(app, "Credit Card", r => r.PayeeName == "Market");
        ClickItem(app, "_Splits…");
        ClickItem(app, "_Paste All Splits", app.SplitGrid);
        Assert.That(target.Splits.Count, Is.EqualTo(3), "the pasted splits are added to the one there");
        Assert.That(target.Splits.GetSplits().Count(s => s.Category?.GetFullName() == "Food:Groceries"), Is.EqualTo(2));
        Assert.That(source.Splits.Count, Is.EqualTo(2), "the source is unchanged");
    }

    [AvaloniaTest]
    public void ItemsAreDisabledWhereTheyDoNotApply()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.Grid.SelectedItem = null;
        MainWindowDriver.Settle();
        Assert.That(Item(app, "Toggle _Accept").IsEnabled, Is.False);
        Assert.That(Item(app, "Accept All").IsEnabled, Is.True);
        Assert.That(Item(app, "Export…").IsEnabled, Is.True);

        Select(app, "Checking", r => r.Transfer != null);
        Assert.That(Item(app, "Categor_y Properties…").IsEnabled, Is.False, "a transfer has no category of its own");
        Assert.That(Item(app, "View Transactions by _Category").IsEnabled, Is.False);
        Assert.That(Item(app, "_Go to related transaction").IsEnabled, Is.True);
    }
}
