using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using MyMoney.App.Reports;
using MyMoney.App.Views;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>The Unaccepted, Future Bills and Account Summary reports.</summary>
public class SimpleReportsTests
{
    private SampleFile? file;

    [TearDown]
    public void DeleteFile() => this.file?.Dispose();

    // ---------------------------------------------------------------- unaccepted

    [AvaloniaTest]
    public void UnacceptedListsOpenAccountsTransactionsWithTheirMemos()
    {
        this.file = new SampleFile(m =>
        {
            Account checking = m.Accounts.FindAccount("Checking");
            Add(m, checking, new DateTime(2026, 11, 25), "Phone Co", -60m, unaccepted: true, memo: "November bill");
            Add(m, checking, new DateTime(2026, 11, 22), "Bakery", -12.34m, unaccepted: true);
            Add(m, checking, new DateTime(2026, 11, 23), "Accepted", -1m, unaccepted: false);
            Add(m, m.Accounts.FindAccount("Credit Card"), new DateTime(2026, 11, 26), "Gas Station", -40m, unaccepted: true);
            // closed accounts are left out
            Add(m, m.Accounts.FindAccount("Old Savings"), new DateTime(2026, 11, 27), "Hidden", -5m, unaccepted: true);
        });
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new UnacceptedReport(app.Money));

        List<string> lines = pane.Writer!.Lines;
        Assert.That(lines[0], Is.EqualTo("Unaccepted Transactions"));
        Assert.That(lines, Does.Contain("Checking"));
        Assert.That(lines, Does.Contain("Credit Card"));
        Assert.That(lines, Does.Not.Contain("Old Savings"));
        Assert.That(lines, Does.Contain("Found 3 unaccepted transactions"));
        Assert.That(lines.Last(), Is.EqualTo("Generated for " + DateTime.Today.ToLongDateString()));

        List<string> texts = MainWindowDriver.Texts(pane).ToList();
        Assert.That(texts, Does.Contain("Payee/Category/Memo"));
        Assert.That(texts, Does.Not.Contain("Accepted"));
        Assert.That(texts, Does.Not.Contain("Hidden"));
        Assert.That(texts, Does.Contain((-12.34m).ToString("C")));
        Assert.That(texts, Does.Contain((-60m).ToString("C")));
        // rows in date order, the memo on its own row under its transaction
        int bakery = texts.IndexOf("Bakery");
        int phone = texts.IndexOf("Phone Co");
        Assert.That(bakery, Is.LessThan(phone));
        Assert.That(texts.IndexOf("November bill"), Is.GreaterThan(phone));
        Assert.That(texts.IndexOf("Gas Station"), Is.GreaterThan(texts.IndexOf("November bill")), "Checking comes before Credit Card");
    }

    [AvaloniaTest]
    public void UnacceptedCountsZeroWhenAllAreAccepted()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new UnacceptedReport(app.Money));

        Assert.That(pane.Writer!.Lines, Is.EqualTo(new[]
        {
            "Unaccepted Transactions",
            "Found 0 unaccepted transactions",
            "Generated for " + DateTime.Today.ToLongDateString(),
        }));
    }

    // ---------------------------------------------------------------- future bills

    [AvaloniaTest]
    public void FutureBillsPredictsAMonthlyBillForTwelveMonths()
    {
        // a 100.00 power bill every 30 days, the last one 5 days ago: the next is due in 25 days
        DateTime last = DateTime.Today.AddDays(-5);
        this.file = new SampleFile(m => AddPowerBills(m, last));
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new FutureBillsReport(app.Money));

        DateTime monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        DateTime end = monthStart.AddYears(1);
        List<DateTime> expected = [];
        for (DateTime due = last.AddDays(30); due < end; due = due.AddMonths(1))
        {
            expected.Add(due);
        }

        List<string> lines = pane.Writer!.Lines;
        Assert.That(lines[0], Is.EqualTo("Future Bills Report"));
        Assert.That(lines[1], Is.EqualTo(string.Format("Total over next 12 months is {0:C}", 100m * expected.Count)));
        for (int i = 0; i < 12; i++)
        {
            Assert.That(lines, Does.Contain(monthStart.AddMonths(i).ToString("Y")), "a heading per month");
        }

        List<string> texts = MainWindowDriver.Texts(pane).ToList();
        Assert.That(texts.Count(t => t == "Power Co"), Is.EqualTo(expected.Count));
        Assert.That(texts.Count(t => t == "Utilities:Power"), Is.EqualTo(expected.Count));
        foreach (DateTime due in expected)
        {
            Assert.That(texts, Does.Contain(due.ToShortDateString()));
        }
        Assert.That(texts.Count(t => t == "Total"), Is.EqualTo(12), "a tally per month");
        Assert.That(texts, Does.Contain((-100.0).ToString("C")));
        Assert.That(texts, Does.Contain((-100m).ToString("C")), "the month's tally");
        Assert.That(texts, Does.Not.Contain("Market"), "two grocery trips are not a recurring bill");
    }

    [AvaloniaTest]
    public void FutureBillsWithoutRecurringPayments()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new FutureBillsReport(app.Money));

        Assert.That(pane.Writer!.Lines, Is.EqualTo(new[]
        {
            "Future Bills Report",
            "No recuring payments found",
            "Generated for " + DateTime.Today.ToLongDateString(),
        }));
    }

    [AvaloniaTest]
    public void FutureBillsLinksToThePayeeAndCategory()
    {
        this.file = new SampleFile(m => AddPowerBills(m, DateTime.Today.AddDays(-5)));
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        FutureBillsReport report = new FutureBillsReport(app.Money);
        List<object> targets = [];
        report.Navigate += (_, target) => targets.Add(target);
        ReportView pane = app.ShowReport(report);

        ClickLink(app, pane, "Utilities:Power");
        Assert.That(targets.Last(), Is.InstanceOf<Category>().And.Property("Name").EqualTo("Utilities:Power"));
        Assert.That(app.Caption, Is.EqualTo("Category: Utilities:Power"));

        pane = app.ShowReport(report);
        ClickLink(app, pane, "Power Co");
        Assert.That(targets.Last(), Is.InstanceOf<Payee>().And.Property("Name").EqualTo("Power Co"));
        Assert.That(app.Caption, Is.EqualTo("Payee: Power Co"));
    }

    // ---------------------------------------------------------------- account summary

    [AvaloniaTest]
    public void AccountSummaryShowsBalancesByTypeAndTheirTotal()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new AccountSummaryReport(app.Money, null));

        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Account Summary as of " + DateTime.Today.ToString("D")));
        List<string> texts = MainWindowDriver.Texts(pane).ToList();
        // Checking 3,000 - 120.50 - 500; card -45.25 + 500; brokerage 1,000 cash + 10 MSFT at 450
        AssertRow(texts, "Checking", 2379.50m);
        AssertRow(texts, "Credit Card", 454.75m);
        AssertRow(texts, "Brokerage", 5500m);
        AssertRow(texts, "All Accounts", 8334.25m);
        Assert.That(texts, Does.Not.Contain("Mortgage"), "zero balances are left out");
        Assert.That(texts, Does.Not.Contain("Old Savings"));
        Assert.That(texts, Does.Not.Contain("Loan Accounts"));
        // the types in enum order, then the total
        int[] order = new[] { "Checking Accounts", "Credit Accounts", "Brokerage Accounts", "Total" }.Select(h => texts.IndexOf(h)).ToArray();
        Assert.That(order, Is.All.GreaterThanOrEqualTo(0));
        Assert.That(order, Is.Ordered);
        Assert.That(texts.Count(t => t == "USD"), Is.EqualTo(4));
    }

    [AvaloniaTest]
    public void AccountSummaryAsOfAnEarlierDate()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        // on Oct 1st only the brokerage deposit had happened
        AccountSummaryReport report = new AccountSummaryReport(app.Money, null) { ReportDate = new DateTime(2026, 10, 1) };
        ReportView pane = app.ShowReport(report);

        Assert.That(pane.Writer!.Lines.First(), Is.EqualTo("Account Summary as of " + new DateTime(2026, 10, 1).ToString("D")));
        List<string> texts = MainWindowDriver.Texts(pane).ToList();
        AssertRow(texts, "Brokerage", 5000m);
        AssertRow(texts, "All Accounts", 5000m);
        Assert.That(texts, Does.Not.Contain("Checking"));
        Assert.That(texts, Does.Not.Contain("Credit Card"));
    }

    [AvaloniaTest]
    public void AccountSummaryNormalizesToThePickedCurrency()
    {
        this.file = new SampleFile(m => m.Currencies.AddCurrency(new Currency { Symbol = "CAD", Name = "Canadian Dollar", Ratio = 0.75m, CultureCode = "en-CA" }));
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        AccountSummaryReport report = new AccountSummaryReport(app.Money, null);
        ReportView pane = app.ShowReport(report);

        ComboBox picker = pane.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "NormalizeCurrencyPicker");
        picker.SelectedItem = "CAD";
        MainWindowDriver.WaitUntil(() => pane.Generating.IsCompleted);
        MainWindowDriver.Settle();

        Assert.That(report.NormalizeCurrency, Is.EqualTo("CAD"));
        List<string> texts = MainWindowDriver.Texts(pane).ToList();
        AssertRow(texts, "Checking", 2379.50m / 0.75m, "CAD");
        AssertRow(texts, "All Accounts", 8334.25m / 0.75m, "CAD");
        Assert.That(pane.Writer!.Lines, Has.Some.StartsWith("Conversion $1 USD is "));

        // a currency the file does not have is reported, and the default one is used
        picker.SelectedItem = "EUR";
        MainWindowDriver.WaitUntil(() => pane.Generating.IsCompleted);
        MainWindowDriver.Settle();
        Assert.That(pane.Writer!.Lines, Does.Contain("Currency EUR not found, please add it using View/Currencies"));
    }

    [AvaloniaTest]
    public void AccountSummaryLinksToTheAccount()
    {
        this.file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new AccountSummaryReport(app.Money, null));

        ClickLink(app, pane, "Credit Card");
        Assert.That(app.Caption, Is.EqualTo("Credit Card"));
        Assert.That(pane.IsVisible, Is.False, "the transactions replace the report");
    }

    // ---------------------------------------------------------------- helpers

    private static Transaction Add(MoneyData m, Account account, DateTime date, string payee, decimal amount, bool unaccepted = false, string? memo = null, Category? category = null)
    {
        Transaction t = m.Transactions.NewTransaction(account);
        t.Date = date;
        t.Payee = m.Payees.FindPayee(payee, true);
        t.Category = category;
        t.Amount = amount;
        t.Memo = memo;
        t.Unaccepted = unaccepted;
        m.Transactions.AddTransaction(t);
        return t;
    }

    /// <summary>Six 100.00 power bills from Checking, 30 days apart, the last on <paramref name="last"/>.</summary>
    private static void AddPowerBills(MoneyData m, DateTime last)
    {
        Account checking = m.Accounts.FindAccount("Checking");
        Category power = m.Categories.FindCategory("Utilities:Power");
        for (int i = 0; i < 6; i++)
        {
            Add(m, checking, last.AddDays(-30 * i), "Power Co", -100m, category: power);
        }
    }

    /// <summary>Asserts the row of <paramref name="name"/> shows <paramref name="amount"/> in <paramref name="symbol"/>.</summary>
    private static void AssertRow(List<string> texts, string name, decimal amount, string symbol = "USD")
    {
        int index = texts.IndexOf(name);
        Assert.That(index, Is.GreaterThanOrEqualTo(0), name);
        Assert.That(texts[index + 1], Is.EqualTo(amount.ToString("C2", CultureInfo.CurrentCulture)), name);
        Assert.That(texts[index + 2], Is.EqualTo(symbol), name);
    }

    /// <summary>Clicks the link that reads <paramref name="text"/> with the headless mouse.</summary>
    private static void ClickLink(MainWindowDriver app, ReportView pane, string text)
    {
        TextBlock link = pane.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text && t.Cursor != null);
        link.BringIntoView();
        MainWindowDriver.Settle();
        Point at = link.TranslatePoint(new Point(link.Bounds.Width / 2, link.Bounds.Height / 2), app.Window)!.Value;
        app.Window.MouseMove(at);
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle();
    }
}
