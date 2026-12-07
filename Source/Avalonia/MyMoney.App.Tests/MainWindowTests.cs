using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace MyMoney.App.Tests;

/// <summary>Editing, saving and prompting in the main window, checked against what ends up on disk.</summary>
public class MainWindowTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    [AvaloniaTest]
    public void OpeningShowsAccountsAndDoesNotMarkEdited()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        MainWindowDriver.Settle(500); // balances are recomputed after loading

        Assert.That(app.Accounts.ItemCount, Is.EqualTo(4), "closed accounts are hidden");
        Assert.That(app.Account("Checking").Balance, Is.EqualTo(2379.50m));
        Assert.That(app.Window.Title, Is.EqualTo("sample.mmdb — MyMoney"));
        Assert.That(app.IsEnabled("SaveButton"), Is.False);
    }

    [AvaloniaTest]
    public void EditsEveryColumnAndSaves()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction t = app.Rows.Single(r => r.PayeeName == "Market");

        Assert.That(app.EditCell(t, "Memo", "Weekly shop"), Is.True);
        Assert.That(app.Window.Title, Does.Contain("Edited"));
        Assert.That(app.IsEnabled("SaveButton"), Is.True);
        Assert.That(app.EditCell(t, "Category", "Utilities:Power"), Is.True);
        Assert.That(app.EditCell(t, "Amount", "-130.00"), Is.True);
        Assert.That(app.EditCell(t, "Date", new DateTime(2026, 11, 4).ToString("d")), Is.True);
        Assert.That(app.EditCell(t, "Num", "1001"), Is.True);
        Assert.That(app.EditCell(t, "Status", "c"), Is.True);
        Assert.That(app.EditCell(t, "Payee", "Corner Shop"), Is.True);

        MainWindowDriver.WaitUntil(() => app.Account("Checking").Balance == 2370m);
        Assert.That(app.Account("Checking").Balance, Is.EqualTo(2370m), "3,000.00 - 130.00 - 500.00");

        app.Click("SaveButton");
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));

        Transaction saved = this.file.Reload().Transactions.GetAllTransactions().Single(r => r.Memo == "Weekly shop");
        Assert.Multiple(() =>
        {
            Assert.That(saved.Category?.Name, Is.EqualTo("Utilities:Power"));
            Assert.That(saved.Amount, Is.EqualTo(-130m));
            Assert.That(saved.Date, Is.EqualTo(new DateTime(2026, 11, 4)));
            Assert.That(saved.Number, Is.EqualTo("1001"));
            Assert.That(saved.Status, Is.EqualTo(TransactionStatus.Cleared));
            Assert.That(saved.PayeeName, Is.EqualTo("Corner Shop"));
        });
    }

    [AvaloniaTest]
    public void RefusesUnknownCategory()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction t = app.Rows.Single(r => r.PayeeName == "Market");

        MainWindowDriver.AnswerNextDialog("Cancel"); // offered to create it
        Assert.That(app.EditCell(t, "Category", "No Such Category"), Is.False);
        Assert.That(t.Category?.Name, Is.EqualTo("Food:Groceries"));
    }

    [AvaloniaTest]
    public void RefusesReconciledAmountWithReason()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction reconciled = app.Rows.Single(r => r.Status == TransactionStatus.Reconciled);

        Assert.That(app.EditCell(reconciled, "Amount", "1"), Is.False);
        Assert.That(reconciled.Amount, Is.EqualTo(3000m));
        Assert.That(app.Status, Does.Contain("reconciled"));
    }

    [AvaloniaTest]
    public void NewTransactionTypedAsTransferUpdatesBothAccounts()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");

        app.Click("NewButton");
        Transaction added = (Transaction)app.Grid.SelectedItem!;
        Assert.That(added.Date.Date, Is.EqualTo(DateTime.Today));
        Assert.That(app.EditCell(added, "Payee", "Transfer to: Credit Card"), Is.True);
        Assert.That(app.EditCell(added, "Amount", "-25"), Is.True);

        Assert.That(added.Transfer, Is.Not.Null);
        Assert.That(added.Transfer!.Transaction.Amount, Is.EqualTo(25m));
        MainWindowDriver.WaitUntil(() => app.Account("Credit Card").Balance == 479.75m);
        Assert.That(app.Account("Credit Card").Balance, Is.EqualTo(479.75m), "-45.25 + 500.00 + 25.00");
    }

    [AvaloniaTest]
    public void DeleteAsksFirstAndRemovesBothSidesOfATransfer()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        List<string> asked = [];
        app.Grid.SelectedItem = app.Rows.Single(r => r.Amount == -500m);
        MainWindowDriver.Settle();

        MainWindowDriver.AnswerNextDialog("No", asked);
        app.Click("DeleteButton");
        Assert.That(app.Rows.Any(r => r.Amount == -500m), Is.True, "answered No");

        MainWindowDriver.AnswerNextDialog("Yes", asked);
        app.Click("DeleteButton");
        Assert.That(app.Rows.Any(r => r.Amount == -500m), Is.False, "answered Yes");
        Assert.That(asked, Has.Count.EqualTo(2).And.All.Contains("Transfer to: Credit Card"));

        app.Click("SaveButton");
        var reloaded = this.file.Reload();
        Assert.That(reloaded.Transactions.GetTransactionsFrom(reloaded.Accounts.FindAccount("Credit Card")), Has.Count.EqualTo(1));
    }

    [AvaloniaTest]
    public void DeletingReconciledTransactionIsRefused()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction reconciled = app.Rows.Single(r => r.Status == TransactionStatus.Reconciled);
        app.Grid.SelectedItem = reconciled;
        MainWindowDriver.Settle();

        MainWindowDriver.AnswerNextDialog("Yes");
        app.Click("DeleteButton");

        Assert.That(app.Rows, Does.Contain(reconciled));
        Assert.That(app.Status, Does.Contain("reconciled"));
    }

    [AvaloniaTest]
    public void ClosingWithChangesAsks()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.EditCell(app.Rows.Single(r => r.PayeeName == "Market"), "Memo", "unsaved");
        bool closed = false;
        app.Window.Closed += (_, _) => closed = true;

        MainWindowDriver.AnswerNextDialog("Cancel");
        app.Window.Close();
        MainWindowDriver.Settle();
        Assert.That(closed, Is.False, "answered Cancel");

        MainWindowDriver.AnswerNextDialog("No");
        app.Window.Close();
        MainWindowDriver.Settle();
        Assert.That(closed, Is.True, "answered No");
        Assert.That(this.file.Reload().Transactions.GetAllTransactions().Any(r => r.Memo == "unsaved"), Is.False);
    }

    [AvaloniaTest]
    public void ClosingAndSavingWritesChanges()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        app.EditCell(app.Rows.Single(r => r.PayeeName == "Market"), "Memo", "kept");

        MainWindowDriver.AnswerNextDialog("Yes");
        app.Window.Close();
        MainWindowDriver.Settle();

        Assert.That(this.file.Reload().Transactions.GetAllTransactions().Any(r => r.Memo == "kept"), Is.True);
    }

    [AvaloniaTest]
    public void CoreMessageBoxAnswersOnUiThread()
    {
        MainWindowDriver.AnswerNextDialog("Yes");
        MessageBoxResult result = MessageBoxEx.Show("Question?", "Core", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        Assert.That(result, Is.EqualTo(MessageBoxResult.Yes));
    }

    [AvaloniaTest]
    public void CoreMessageBoxAnswersFromWorkerThread()
    {
        Task<MessageBoxResult> worker = Task.Run(() => MessageBoxEx.Show("Question?", "Core", MessageBoxButton.YesNo));
        MainWindowDriver.AnswerNextDialog("No");
        MainWindowDriver.WaitUntil(() => worker.IsCompleted);
        Assert.That(worker.IsCompleted, Is.True);
        Assert.That(worker.Result, Is.EqualTo(MessageBoxResult.No));
    }

    [AvaloniaTest]
    public void InvestmentColumnsShowOnlyForInvestmentAccounts()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        string[] investment = ["Activity", "Security", "Units", "Unit Price"];

        app.SelectAccount("Brokerage");
        Assert.That(app.VisibleColumns, Is.SupersetOf(investment));
        Assert.That(app.Grid.IsReadOnly, Is.False);
        Transaction buy = app.Rows.Single(r => r.InvestmentType == InvestmentType.Buy);
        Assert.That(buy.InvestmentSecurity.ToString(), Is.EqualTo("MSFT"));

        foreach (string column in new[] { "Payee", "Category", "Memo" })
        {
            Assert.That(app.Grid.Columns.Single(c => (string?)c.Header == column).ActualWidth, Is.GreaterThanOrEqualTo(120), column);
        }

        app.SelectAccount("Checking");
        Assert.That(app.VisibleColumns, Has.None.AnyOf(investment));
    }

    [AvaloniaTest]
    public void EditsInvestmentColumnsAndSaves()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Brokerage");
        Transaction t = app.Rows.Single(r => r.InvestmentType == InvestmentType.Buy);

        Assert.That(app.EditCell(t, "Activity", "Sell"), Is.True);
        Assert.That(app.EditCell(t, "Security", "Total Market"), Is.True, "found by name");
        Assert.That(app.EditCell(t, "Units", "2.5"), Is.True);
        Assert.That(app.EditCell(t, "Unit Price", "250.1234"), Is.True);
        Assert.That(app.EditCell(t, "Amount", "625.31"), Is.True);
        app.Click("SaveButton");

        Transaction saved = this.file.Reload().Transactions.GetAllTransactions().Single(r => r.Amount == 625.31m);
        Assert.Multiple(() =>
        {
            Assert.That(saved.InvestmentType, Is.EqualTo(InvestmentType.Sell));
            Assert.That(saved.InvestmentSecurity?.Symbol, Is.EqualTo("VTI"));
            Assert.That(saved.InvestmentUnits, Is.EqualTo(2.5m));
            Assert.That(saved.InvestmentUnitPrice, Is.EqualTo(250.1234m));
        });
    }

    [AvaloniaTest]
    public void NewInvestmentTransactionBySymbol()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Brokerage");

        app.Click("NewButton");
        Transaction added = (Transaction)app.Grid.SelectedItem!;
        Assert.That(app.EditCell(added, "Activity", "Buy"), Is.True);
        Assert.That(app.EditCell(added, "Security", "vti"), Is.True, "symbols match regardless of case");
        Assert.That(app.EditCell(added, "Units", "3"), Is.True);
        Assert.That(app.EditCell(added, "Unit Price", "300"), Is.True);
        Assert.That(app.EditCell(added, "Amount", "-900"), Is.True);

        Assert.That(added.InvestmentSecurity?.Symbol, Is.EqualTo("VTI"));
        Assert.That(added.InvestmentUnits, Is.EqualTo(3m));
    }

    [AvaloniaTest]
    public void RefusesNegativeUnitsAndUnknownSecurity()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Brokerage");
        Transaction t = app.Rows.Single(r => r.InvestmentType == InvestmentType.Buy);

        Assert.That(app.EditCell(t, "Units", "-5"), Is.False);
        Assert.That(t.InvestmentUnits, Is.EqualTo(10m));
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));

        MainWindowDriver.AnswerNextDialog("Cancel"); // offered to create it
        Assert.That(app.EditCell(t, "Security", "NOPE"), Is.False);
        Assert.That(t.InvestmentSecurity?.Symbol, Is.EqualTo("MSFT"));
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));
    }

    [AvaloniaTest]
    public void LoanAccountsShowTheLoansView()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Mortgage");

        MyMoney.App.Views.LoansView loans = app.Get<MyMoney.App.Views.LoansView>("LoansPane");
        Assert.That(loans.IsVisible, Is.True);
        Assert.That(app.Get<MyMoney.App.Views.TransactionsView>("Transactions").IsVisible, Is.False);
        Assert.That(loans.Account?.Name, Is.EqualTo("Mortgage"));
        Assert.That(app.Accounts.SelectedItem, Is.SameAs(app.Account("Mortgage")), "the loan stays picked");
        Assert.That(app.Status, Is.EqualTo("0 Payments"));

        app.SelectAccount("Checking");
        Assert.That(loans.IsVisible, Is.False);
        Assert.That(app.Caption, Is.EqualTo("Checking"));
    }

    [AvaloniaTest]
    public void RentalsSectionFollowsTheFilesSettings()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Expander rentals = app.Get<Expander>("RentalsSection");
        Assert.That(rentals.IsVisible, Is.False);

        app.ClickMenu("MenuViewRentals");
        Assert.That(rentals.IsVisible && rentals.IsExpanded, Is.True);
        Assert.That(DatabaseSettings.LoadFrom(new SqliteDatabase { DatabasePath = this.file.Path }).RentalManagement, Is.True, "saved in the file's settings");

        MainWindowDriver reopened = new MainWindowDriver(this.file.Path);
        Assert.That(reopened.Get<Expander>("RentalsSection").IsVisible, Is.True);
    }

    [AvaloniaTest]
    public void TypingReachesTheDataOnlyWhenCommitted()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction t = app.Rows.Single(r => r.PayeeName == "Market");

        // each keystroke used to set the payee, creating "Z", "Ze" and "Zed"
        app.TypeWithoutCommitting(t, "Payee", "Zed");
        Assert.That(t.PayeeName, Is.EqualTo("Market"));
        app.Grid.CancelEdit();
        MainWindowDriver.Settle();
        Assert.That(t.PayeeName, Is.EqualTo("Market"));
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));

        Assert.That(app.EditCell(t, "Payee", "Zed"), Is.True);
        Assert.That(t.PayeeName, Is.EqualTo("Zed"));
        app.Click("SaveButton");
        string[] payees = this.file.Reload().Payees.GetPayeesAsList().Select(p => p.Name).ToArray();
        Assert.That(payees, Does.Contain("Zed").And.None.EqualTo("Z").And.None.EqualTo("Ze"));
    }

    [AvaloniaTest]
    public void SuggestsPayeesTransfersCategoriesAndSecurities()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Brokerage");
        Transaction t = app.Rows.Single(r => r.InvestmentType == InvestmentType.Buy);

        IEnumerable<string> SuggestionsFor(string column)
        {
            TextBox editor = app.TypeWithoutCommitting(t, column, "");
            AutoCompleteBox box = editor.FindAncestorOfType<AutoCompleteBox>()!;
            List<string> items = box.ItemsSource!.Cast<string>().ToList();
            app.Grid.CancelEdit();
            MainWindowDriver.Settle();
            return items;
        }

        Assert.That(SuggestionsFor("Payee"), Is.SupersetOf(new[] { "Market", "Employer", "Transfer to: Checking", "Transfer to: Credit Card" }));
        Assert.That(SuggestionsFor("Category"), Is.SupersetOf(new[] { "Food:Groceries", "Salary", "Utilities:Power" }));
        Assert.That(SuggestionsFor("Security"), Is.SupersetOf(new[] { "MSFT", "Microsoft", "VTI", "Total Market" }));
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));
    }

    [AvaloniaTest]
    public void PayeeCompletesAsYouType()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction t = app.Rows.Single(r => r.PayeeName == "Employer");

        Assert.That(app.EditCell(t, "Payee", "Mar"), Is.True);
        Assert.That(t.PayeeName, Is.EqualTo("Market"), "the suggestion completing \"Mar\" is accepted on commit");
    }

    [AvaloniaTest]
    public void TypingANewCategoryOffersToCreateIt()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction t = app.Rows.Single(r => r.PayeeName == "Market");

        MainWindowDriver.AnswerNextDialog("Create");
        Assert.That(app.EditCell(t, "Category", "Food:Dining Out"), Is.True);

        Assert.That(t.Category?.Name, Is.EqualTo("Food:Dining Out"));
        Assert.That(t.Category!.Type, Is.EqualTo(CategoryType.Expense), "a payment defaults to an expense");
        Assert.That(t.Category.ParentCategory?.Name, Is.EqualTo("Food"));
        app.Click("SaveButton");
        Assert.That(this.file.Reload().Categories.FindCategory("Food:Dining Out"), Is.Not.Null);
    }

    [AvaloniaTest]
    public void TypingANewSecurityOffersToCreateIt()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Brokerage");
        Transaction t = app.Rows.Single(r => r.InvestmentType == InvestmentType.Buy);

        MainWindowDriver.AnswerNextDialog("Create", beforeAnswer: dialog =>
            dialog.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "NameBox").Text = "Apple");
        Assert.That(app.EditCell(t, "Security", "aapl"), Is.True);

        Assert.That(t.InvestmentSecurity?.Symbol, Is.EqualTo("AAPL"));
        Assert.That(t.InvestmentSecurity?.Name, Is.EqualTo("Apple"));
        Assert.That(t.InvestmentSecurity?.SecurityType, Is.EqualTo(SecurityType.Equity));
    }
}
