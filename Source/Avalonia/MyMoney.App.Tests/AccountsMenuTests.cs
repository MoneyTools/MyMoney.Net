using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Views;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>The accounts list's context menu: properties, new account, new loan and delete.</summary>
public class AccountsMenuTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static void ClickContextItem(MainWindowDriver app, string header)
    {
        MenuItem item = app.Accounts.ContextMenu!.Items.OfType<MenuItem>().Single(i => (string?)i.Header == header);
        Assert.That(item.IsEnabled, Is.True, $"{header} is disabled");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();
    }

    private static T Field<T>(Window dialog, string name) where T : Control
        => dialog.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaTest]
    public void NewAccountIsAddedSelectedAndSaved()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            Field<TextBox>(dialog, "AccountNameBox").Text = "Emergency Fund";
            Field<TextBox>(dialog, "AccountNumberBox").Text = "555-1";
            Field<ComboBox>(dialog, "AccountTypeCombo").SelectedItem = AccountType.Savings;
            Field<ComboBox>(dialog, "TaxStatusCombo").SelectedItem = TaxStatus.TaxFree;
            Field<TextBox>(dialog, "OpeningBalanceBox").Text = 1000.50m.ToString("N2");
            Field<AutoCompleteBox>(dialog, "CurrencyBox").Text = "cad";
            Field<TextBox>(dialog, "ReconcileWarningBox").Text = "3";
            Field<TextBox>(dialog, "AccountDescriptionBox").Text = "Rainy days";
        });
        ClickContextItem(app, "_New Account…");

        Account added = app.Money.Accounts.FindAccount("Emergency Fund");
        Assert.That(added, Is.Not.Null);
        Assert.That(app.Accounts.SelectedItem, Is.EqualTo(added));
        Assert.That(app.Get<TransactionsView>("Transactions").Account, Is.EqualTo(added));
        Assert.That(app.Money.Currencies.FindCurrency("CAD")?.Name, Does.Contain("Canadian"), "a new currency is added, as in WPF");

        app.Click("SaveButton");
        Account saved = this.file.Reload().Accounts.FindAccount("Emergency Fund");
        Assert.That((saved.AccountId, saved.Type, saved.TaxStatus, saved.OpeningBalance, saved.Currency, saved.ReconcileWarning, saved.Description),
            Is.EqualTo(("555-1", AccountType.Savings, TaxStatus.TaxFree, 1000.50m, "CAD", 3, "Rainy days")));
    }

    [AvaloniaTest]
    public void PropertiesEditTheSelectedAccount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Credit Card");
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            Assert.That(Field<TextBox>(dialog, "AccountNameBox").Text, Is.EqualTo("Credit Card"));
            Assert.That(Field<ComboBox>(dialog, "AccountTypeCombo").SelectedItem, Is.EqualTo(AccountType.Credit));
            Assert.That(Field<ComboBox>(dialog, "AccountTypeCombo").Items, Does.Not.Contain(AccountType.Loan), "loans have their own dialog");
            Field<TextBox>(dialog, "AccountNameBox").Text = "Visa";
            Field<TextBox>(dialog, "OnlineAccountIdBox").Text = "XXXX1111";
            Field<CheckBox>(dialog, "ClosedBox").IsChecked = true;
        });
        ClickContextItem(app, "_Properties…");

        Account visa = app.Money.Accounts.FindAccount("Visa");
        Assert.That((visa.IsClosed, visa.OfxAccountId), Is.EqualTo((true, "XXXX1111")));
        Assert.That(app.Accounts.Items.OfType<Account>(), Does.Not.Contain(visa), "closed accounts are hidden");
        Assert.That(app.Status, Does.Not.Contain("Could not"));
        app.Click("SaveButton");
        Account saved = this.file.Reload().Accounts.FindAccount("Visa");
        Assert.That((saved.IsClosed, saved.OfxAccountId, saved.Type), Is.EqualTo((true, "XXXX1111", AccountType.Credit)));
    }

    [AvaloniaTest]
    public void BadValuesAreRefused()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Credit Card");
        List<string> errors = [];
        bool okEnabled = true;
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog => Field<TextBox>(dialog, "AccountNameBox").Text = "Checking");
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            errors.Add(Field<TextBlock>(dialog, "AccountErrorText").Text!);
            Field<TextBox>(dialog, "AccountNameBox").Text = "Card";
            Field<TextBox>(dialog, "OpeningBalanceBox").Text = "lots";
        });
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            errors.Add(Field<TextBlock>(dialog, "AccountErrorText").Text!);
            Field<TextBox>(dialog, "OpeningBalanceBox").Text = "0";
            Field<AutoCompleteBox>(dialog, "CurrencyBox").Text = "XYZ";
        });
        MainWindowDriver.AnswerNextDialog("Cancel", beforeAnswer: dialog =>
        {
            errors.Add(Field<TextBlock>(dialog, "AccountErrorText").Text!);
            Field<TextBox>(dialog, "AccountNameBox").Text = "Bad:Name";
            okEnabled = Field<Button>(dialog, "AccountOkButton").IsEnabled;
        });
        ClickContextItem(app, "_Properties…");

        Assert.That(errors[0], Does.Contain("already an account named \"Checking\""));
        Assert.That(errors[1], Does.Contain("'lots' is not an amount"));
        Assert.That(errors[2], Does.Contain("'XYZ' is not a currency code"));
        Assert.That(okEnabled, Is.False, "names with : are refused, as in WPF");
        Assert.That(app.Money.Accounts.FindAccount("Credit Card"), Is.Not.Null, "cancel changes nothing");
    }

    [AvaloniaTest]
    public void DeleteAsksThenSelectsTheNextAccount()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        List<Account> shown = app.Accounts.Items.OfType<Account>().ToList();
        Account checking = app.Account("Checking");
        Account next = shown[shown.IndexOf(checking) + 1];
        app.SelectAccount("Checking");

        MainWindowDriver.AnswerNextDialog("No");
        ClickContextItem(app, "Delete _Account");
        Assert.That(app.Accounts.Items.OfType<Account>(), Does.Contain(checking));

        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("Yes", seen);
        ClickContextItem(app, "Delete _Account");
        Assert.That(seen.Single(), Does.Contain("'Checking'"));
        Assert.That(app.Accounts.Items.OfType<Account>(), Does.Not.Contain(checking));
        Assert.That(app.Accounts.SelectedItem, Is.EqualTo(next));
        Assert.That(app.Get<TransactionsView>("Transactions").Account, Is.EqualTo(next));

        app.Click("SaveButton");
        Assert.That(MyMoney.App.Dialogs.Modal.OpenDialogs.OfType<MessageDialog>().Select(d => d.FindControl<TextBox>("DetailsText")!.Text), Is.Empty);
        Assert.That(this.file.Reload().Accounts.FindAccount("Checking"), Is.Null);
    }

    [AvaloniaTest]
    public void NewLoanUsesTheLoanDialogAndShowsTheLoansView()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
            dialog.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && t.IsEnabled).Text = "Car Loan");
        ClickContextItem(app, "New _Loan…");
        Account loan = app.Money.Accounts.FindAccount("Car Loan");
        Assert.That(loan?.Type, Is.EqualTo(AccountType.Loan));
        Assert.That(app.Get<LoansView>("LoansPane").IsVisible, Is.True);
    }

    [AvaloniaTest]
    public void ItemsNeedingAnAccountAreDisabledWithoutOne()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.Accounts.SelectedItem = null;
        app.Accounts.ContextMenu!.Open(app.Accounts);
        MainWindowDriver.Settle();
        MenuItem Item(string header) => app.Accounts.ContextMenu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == header);
        Assert.That((Item("_Properties…").IsEnabled, Item("Delete _Account").IsEnabled, Item("_New Account…").IsEnabled), Is.EqualTo((false, false, true)));
        app.Accounts.ContextMenu.Close();
    }
}
