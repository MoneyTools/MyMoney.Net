using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MyMoney.App.Views;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>Hosts a view in a window of its own (the views are not part of the main window yet) and drives it.</summary>
internal static class HostedView
{
    /// <summary>Opens the sample file into a fresh copy of the data, with the database to save it to.</summary>
    public static (MoneyData Money, SqliteDatabase Database) Open(SampleFile file)
    {
        SqliteDatabase database = new SqliteDatabase { DatabasePath = file.Path };
        database.Create();
        return (database.Load(null), database);
    }

    /// <summary>Shows <paramref name="content"/> in a new window.</summary>
    public static Window Show(Control content)
    {
        Window window = new Window { Width = 1100, Height = 700, Content = content };
        window.Show();
        MainWindowDriver.Settle();
        return window;
    }

    /// <summary>Clicks the button named <paramref name="name"/> in <paramref name="root"/>.</summary>
    public static void Click(Control root, string name)
    {
        Button button = Find<Button>(root, name);
        Assert.That(button.IsEffectivelyEnabled, Is.True, $"{name} is disabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        MainWindowDriver.Settle();
    }

    /// <summary>The control named <paramref name="name"/> in <paramref name="root"/>.</summary>
    public static T Find<T>(Control root, string name) where T : Control
        => root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
            ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}");

    /// <summary>A control of a dialog by name (also on tabs not shown).</summary>
    public static T Field<T>(Window dialog, string name) where T : Control
        => dialog.FindControl<T>(name) ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}");

    /// <summary>As <see cref="MainWindowDriver.EditCell(DataGrid, object, string, string)"/>, typing into <paramref name="window"/>.</summary>
    public static bool EditCell(Window window, DataGrid grid, object row, string column, string text)
    {
        grid.SelectedItem = row;
        grid.CurrentColumn = grid.Columns.Single(c => (string?)c.Header == column);
        grid.ScrollIntoView(row, grid.CurrentColumn);
        MainWindowDriver.Settle();
        if (!grid.BeginEdit())
        {
            return false;
        }
        MainWindowDriver.Settle();
        TextBox? editor = grid.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsVisible);
        if (editor == null)
        {
            grid.CancelEdit();
            return false;
        }
        editor.Focus();
        editor.SelectAll();
        foreach (char c in text)
        {
            window.KeyTextInput(c.ToString());
            Dispatcher.UIThread.RunJobs();
        }
        MainWindowDriver.Settle();
        bool committed = grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!committed)
        {
            grid.CancelEdit();
        }
        MainWindowDriver.Settle();
        return committed;
    }
}

/// <summary>
/// The loans view: payments built from the transactions in a loan's principal and interest categories and from payments
/// added by hand, with the rate each implies and the balance after each, checked against hand calculations.
/// </summary>
public class LoansViewTests
{
    private SampleFile file = null!;

    /// <summary>
    /// Mortgage: borrowed 200,000.00 (deposited in Checking on 2026-01-15, in House:Principal); paid 1,500.00 on
    /// 2026-02-01 (1,000.00 principal + 500.00 interest) and 2026-03-01 (1,002.50 + 497.50), split transactions from
    /// Checking; and a payment added by hand on 2026-04-01 (1,005.01 + 494.99).
    /// </summary>
    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        Account checking = m.Accounts.FindAccount("Checking");
        Account mortgage = m.Accounts.FindAccount("Mortgage");
        Category principal = m.Categories.GetOrCreateCategory("House:Principal", CategoryType.Expense);
        Category interest = m.Categories.GetOrCreateCategory("House:Interest", CategoryType.Expense);
        mortgage.CategoryForPrincipal = principal;
        mortgage.CategoryForInterest = interest;

        Transaction Add(string date, decimal amount, Category? category)
        {
            Transaction t = m.Transactions.NewTransaction(checking);
            t.Date = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture);
            t.Payee = m.Payees.FindPayee("Bank", true);
            t.Category = category;
            t.Amount = amount;
            m.Transactions.AddTransaction(t);
            return t;
        }
        void Payment(string date, decimal p, decimal i)
        {
            Transaction t = Add(date, p + i, null);
            foreach ((Category c, decimal amount) in new[] { (principal, p), (interest, i) })
            {
                Split s = t.NonNullSplits.NewSplit();
                s.Category = c;
                s.Amount = amount;
                t.Splits.AddSplit(s);
            }
            t.Category = m.Categories.Split;
        }
        Add("2026-01-15", 200000m, principal);
        Payment("2026-02-01", -1000m, -500m);
        Payment("2026-03-01", -1002.50m, -497.50m);
        m.LoanPayments.Add(new LoanPayment
        {
            AccountId = mortgage.Id,
            Date = new DateTime(2026, 4, 1),
            Principal = -1005.01m,
            Interest = -494.99m,
            Memo = "Statement",
        });
    });

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private sealed record Shown(MoneyData Money, SqliteDatabase Database, LoansView View, Window Window, List<string> Messages);

    private Shown ShowMortgage()
    {
        (MoneyData money, SqliteDatabase database) = HostedView.Open(this.file);
        LoansView view = new LoansView { Money = money };
        List<string> messages = [];
        view.Message += messages.Add;
        Window window = HostedView.Show(view);
        view.ShowAccount(money.Accounts.FindAccount("Mortgage"));
        MainWindowDriver.Settle();
        return new Shown(money, database, view, window, messages);
    }

    private static DataGrid Grid(Shown s) => HostedView.Find<DataGrid>(s.View, "LoanGrid");

    private static (DateTime Date, decimal Payment, decimal Principal, decimal Interest, decimal Percentage, decimal Balance)[] Rows(LoansView view)
        => view.Payments.Select(p => (p.Date, p.Payment, p.Principal, p.Interest, p.Percentage, p.Balance)).ToArray();

    [AvaloniaTest]
    public void PaymentsSplitIntoPrincipalAndInterestWithRateAndBalance()
    {
        Shown s = this.ShowMortgage();
        // the rate is interest x 12 / balance owed before the payment; the balance goes down by the principal
        // 500.00 x 12 / 200,000.00 = 3%; 497.50 x 12 / 199,000.00 = 3%; 494.99 x 12 / 197,997.50 = 2.99998...% -> 3.0000
        Assert.That(Rows(s.View), Is.EqualTo(new[]
        {
            (new DateTime(2026, 1, 15), 200000m, 200000m, 0m, 0m, -200000m),
            (new DateTime(2026, 2, 1), -1500m, -1000m, -500m, 3m, -199000m),
            (new DateTime(2026, 3, 1), -1500m, -1002.50m, -497.50m, 3m, -197997.50m),
            (new DateTime(2026, 4, 1), -1500m, -1005.01m, -494.99m, 3m, -196992.49m),
        }));
        Assert.That(s.Money.Accounts.FindAccount("Mortgage").Balance, Is.EqualTo(-196992.49m), "the account's balance is the last one");
        Assert.That(s.Messages.Last(), Is.EqualTo("4 Payments"));
        Assert.That(Grid(s).Columns.Select(c => (string?)c.Header), Is.EqualTo(new[] { "Date", "Source", "Payment", "Principal", "Interest", "%", "Balance" }));
        Assert.That(s.View.Payments[1].Source, Is.EqualTo("Checking>Split"));
        Assert.That(s.View.Payments[3].Source, Is.EqualTo("Statement"));
    }

    [AvaloniaTest]
    public void TheChartShowsPrincipalAndInterestPaidEachYear()
    {
        Shown s = this.ShowMortgage();
        Charts.BarChart chart = HostedView.Find<Charts.BarChart>(s.View, "LoanChart");
        // the first payment (the 200,000.00 borrowed) only sets the starting principal, as in WPF
        Charts.ChartData data = chart.Data!;
        Assert.That(data.Series.Select(x => x.Name), Is.EqualTo(new[] { "Interest", "Principal" }));
        Assert.That(data.Series[0].Values.Select(v => (v.Label, v.Value)), Is.EqualTo(new[] { ("2026", 1492.49) }));
        Assert.That(data.Series[1].Values.Select(v => (v.Label, v.Value)), Is.EqualTo(new[] { ("2026", 3007.51) }));
        Assert.That(s.View.ChartTotals, Is.EqualTo((3007.51m, 1492.49m)));
        Assert.That(HostedView.Find<TextBlock>(s.View, "LoanInterestTotal").Text, Is.EqualTo(1492.49m.ToString("C")));
        Assert.That(chart.GetBars(), Has.Count.EqualTo(2), "drawn");

        // a rate change moves money between principal and interest: the chart follows
        Assert.That(HostedView.EditCell(s.Window, Grid(s), s.View.Payments[2], "%", "6"), Is.True);
        MainWindowDriver.Settle();
        Assert.That(s.View.ChartTotals, Is.EqualTo((1000m + 505m + 1005.01m, 500m + 995m + 494.99m)));
    }

    [AvaloniaTest]
    public void ExportWritesThePaymentsAsCsv()
    {
        Shown s = this.ShowMortgage();
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            s.View.ExportCsv(path);
            string[] lines = File.ReadAllLines(path);
            Assert.That(lines[0], Is.EqualTo("Date,Account,Payment,Percentage,Principal,Interest,Balance"));
            Assert.That(lines, Has.Length.EqualTo(5));
            // the account each payment came from (WPF writes this column empty)
            string date = new DateTime(2026, 2, 1).ToShortDateString();
            Assert.That(lines[2], Is.EqualTo($"\"{date}\",\"Checking\",\"{(-1500m).ToString("C2")}\",\"3.000%\",\"{(-1000m).ToString("C2")}\",\"{(-500m).ToString("C2")}\",\"{(-199000m).ToString("C2")}\""));
            Assert.That(lines[4], Does.StartWith($"\"{new DateTime(2026, 4, 1).ToShortDateString()}\",\"Mortgage\","), "added by hand: the loan itself");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaTest]
    public void ChangingTheRateRecomputesThePaymentAndIsSavedInItsSplits()
    {
        Shown s = this.ShowMortgage();
        LoanPaymentAggregation march = s.View.Payments[2];
        Assert.That(HostedView.EditCell(s.Window, Grid(s), march, "%", "6"), Is.True);
        MainWindowDriver.Settle();

        // 199,000.00 x 6% / 12 = 995.00 interest, so 1,500.00 - 995.00 = 505.00 principal; balance 199,000.00 - 505.00
        Assert.That((march.Principal, march.Interest, march.Percentage, march.Balance), Is.EqualTo((-505m, -995m, 6m, -198495m)));
        // the payment added by hand keeps its amounts; its rate follows the new balance: 494.99 x 12 / 198,495.00 = 2.99246%
        LoanPaymentAggregation april = s.View.Payments[3];
        Assert.That((april.Principal, april.Interest, april.Percentage, april.Balance), Is.EqualTo((-1005.01m, -494.99m, 2.9925m, -197489.99m)));

        s.Money.Save(s.Database);
        MoneyData reloaded = this.file.Reload();
        Transaction saved = reloaded.Transactions.GetTransactionsFrom(reloaded.Accounts.FindAccount("Checking")).Single(t => t.Date == new DateTime(2026, 3, 1));
        Assert.That(saved.Splits.GetSplits().Select(x => (x.Category.Name, x.Amount)),
            Is.EquivalentTo(new[] { ("House:Principal", -505m), ("House:Interest", -995m) }));
        Assert.That(saved.Amount, Is.EqualTo(-1500m));
        Assert.That(new Loan(reloaded, reloaded.Accounts.FindAccount("Mortgage")).Payments.Last().Balance, Is.EqualTo(-197489.99m));
    }

    [AvaloniaTest]
    public void ChangingThePrincipalOfAPaymentAddedByHandMakesTheRestInterest()
    {
        Shown s = this.ShowMortgage();
        LoanPaymentAggregation april = s.View.Payments[3];
        Assert.That(HostedView.EditCell(s.Window, Grid(s), april, "Principal", "-1100"), Is.True);
        MainWindowDriver.Settle();

        // 1,500.00 - 1,100.00 = 400.00 interest: 400.00 x 12 / 197,997.50 = 2.42427%; balance 197,997.50 - 1,100.00
        Assert.That((april.Principal, april.Interest, april.Percentage, april.Balance), Is.EqualTo((-1100m, -400m, 2.4243m, -196897.50m)));
        s.Money.Save(s.Database);
        LoanPayment saved = this.file.Reload().LoanPayments.GetList().Single();
        Assert.That((saved.Principal, saved.Interest, saved.Memo), Is.EqualTo((-1100m, -400m, "Statement")));
    }

    [AvaloniaTest]
    public void AmountsFromATransactionWithoutSplitsCannotBeTyped()
    {
        Shown s = this.ShowMortgage();
        LoanPaymentAggregation borrowed = s.View.Payments[0];
        Assert.That(HostedView.EditCell(s.Window, Grid(s), borrowed, "Principal", "1"), Is.False, "nothing would store it");
        Assert.That(HostedView.EditCell(s.Window, Grid(s), s.View.Payments[1], "Date", "2026-02-02"), Is.False, "dates belong to the transaction");
        Assert.That(s.Messages.Last(), Does.Contain("comes from a transaction"));
        Assert.That(borrowed.Principal, Is.EqualTo(200000m));
    }

    [AvaloniaTest]
    public void NewPaymentAddedByHandIsSaved()
    {
        Shown s = this.ShowMortgage();
        Grid(s).SelectedItem = s.View.Payments.Last();
        HostedView.Click(s.View, "NewLoanPaymentButton");
        Grid(s).CancelEdit();
        LoanPaymentAggregation added = s.View.Payments.Last();
        Assert.That(added.Date, Is.EqualTo(new DateTime(2026, 5, 1)), "a month after the selected payment");
        Assert.That(added.LoanPayementManualEntry, Is.Not.Null);

        Assert.That(HostedView.EditCell(s.Window, Grid(s), added, "Payment", "-1500"), Is.True);
        Assert.That(HostedView.EditCell(s.Window, Grid(s), added, "Principal", "-1010"), Is.True);
        Assert.That(HostedView.EditCell(s.Window, Grid(s), added, "Source", "May statement"), Is.True);
        MainWindowDriver.Settle();
        Assert.That((added.Principal, added.Interest, added.Balance), Is.EqualTo((-1010m, -490m, -195982.49m)));

        s.Money.Save(s.Database);
        LoanPayment saved = this.file.Reload().LoanPayments.GetList().Single(p => p.Date == new DateTime(2026, 5, 1));
        Assert.That((saved.Principal, saved.Interest, saved.Memo), Is.EqualTo((-1010m, -490m, "May statement")));
    }

    [AvaloniaTest]
    public void OnlyPaymentsAddedByHandAreDeleted()
    {
        Shown s = this.ShowMortgage();
        Grid(s).SelectedItem = s.View.Payments[1];
        MainWindowDriver.Settle();
        Assert.That(HostedView.Find<Button>(s.View, "DeleteLoanPaymentButton").IsEnabled, Is.False);

        Grid(s).SelectedItem = s.View.Payments[3];
        MainWindowDriver.Settle();
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("Yes", seen);
        HostedView.Click(s.View, "DeleteLoanPaymentButton");
        Assert.That(seen.Single(), Does.Contain("delete"));
        Assert.That(s.View.Payments, Has.Count.EqualTo(3));
        Assert.That(s.Money.Accounts.FindAccount("Mortgage").Balance, Is.EqualTo(-197997.50m));

        s.Money.Save(s.Database);
        Assert.That(this.file.Reload().LoanPayments.GetList(), Is.Empty);
    }

    [AvaloniaTest]
    public void GoesToThePaymentsTransaction()
    {
        Shown s = this.ShowMortgage();
        Transaction? shown = null;
        s.View.ShowTransaction += t => shown = t;
        Grid(s).SelectedItem = s.View.Payments[3];
        MainWindowDriver.Settle();
        Assert.That(HostedView.Find<Button>(s.View, "LoanTransactionButton").IsEnabled, Is.False, "added by hand: no transaction");

        Grid(s).SelectedItem = s.View.Payments[1];
        MainWindowDriver.Settle();
        HostedView.Click(s.View, "LoanTransactionButton");
        Assert.That(shown, Is.SameAs(s.View.Payments[1].Transaction));
        Assert.That(shown!.Date, Is.EqualTo(new DateTime(2026, 2, 1)));
    }

    [AvaloniaTest]
    public void LoanPropertiesAreSavedAndChoseThePayments()
    {
        Shown s = this.ShowMortgage();
        Account? changed = null;
        s.View.AccountChanged += a => changed = a;
        string? error = null;
        // a category that does not exist is refused, then the dialog is filled in properly
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
            HostedView.Field<AutoCompleteBox>(dialog, "LoanInterestCategoryBox").Text = "No Such Category");
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            error = HostedView.Field<TextBlock>(dialog, "LoanErrorText").Text;
            Assert.That(HostedView.Field<AutoCompleteBox>(dialog, "LoanPrincipalCategoryBox").Text, Is.EqualTo("House:Principal"));
            HostedView.Field<TextBox>(dialog, "LoanNameBox").Text = "Home Loan";
            HostedView.Field<TextBox>(dialog, "LoanReferenceBox").Text = "LN-42";
            HostedView.Field<TextBox>(dialog, "LoanDescriptionBox").Text = "30 years fixed";
            HostedView.Field<AutoCompleteBox>(dialog, "LoanInterestCategoryBox").Text = "Utilities:Power";
            HostedView.Field<ComboBox>(dialog, "LoanCurrencyBox").SelectedItem = "CAD";
        });
        HostedView.Click(s.View, "EditLoanButton");
        MainWindowDriver.WaitUntil(() => changed != null);

        Assert.That(error, Does.Contain("No Such Category"));
        Assert.That(changed?.Name, Is.EqualTo("Home Loan"));
        Assert.That(HostedView.Find<TextBlock>(s.View, "LoanCaptionText").Text, Is.EqualTo("Loan - Home Loan"));
        // without the interest category the split payments only count their principal
        Assert.That(s.View.Payments.Select(p => (p.Principal, p.Interest)), Is.EqualTo(new[]
        {
            (200000m, 0m), (-1000m, 0m), (-1002.50m, 0m), (-1005.01m, -494.99m),
        }));

        s.Money.Save(s.Database);
        Account saved = this.file.Reload().Accounts.FindAccount("Home Loan");
        Assert.That((saved.Type, saved.AccountId, saved.Description, saved.Currency), Is.EqualTo((AccountType.Loan, "LN-42", "30 years fixed", "CAD")));
        Assert.That((saved.CategoryForPrincipal?.GetFullName(), saved.CategoryForInterest?.GetFullName()), Is.EqualTo(("House:Principal", "Utilities:Power")));
    }
}
