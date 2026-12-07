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

/// <summary>The income tax report and the W2 report, on tax-linked categories, paychecks and security sales.</summary>
public class TaxReportsTests
{
    private SampleFile file = null!;

    /// <summary>
    /// On top of the sample: Salary is W-2 salary (3,000.00 on 2026-11-01), plus a June 2026 paycheck split into Bonus
    /// (also W-2 salary) 1,000.00, federal withholding -250.00 and state withholding -50.00, and a December 2025
    /// paycheck of 2,500.00. Interest income in Checking 12.34 (2026-03-31), 10.00 (2026-06-30) and 5.00 (2025-12-15);
    /// a 100.00 charity gift to Red Cross (2026-04-01); 8.25 sales tax on a purchase (2026-05-01); a 30.00 MSFT
    /// dividend in Brokerage (2026-11-10). Sales: 4 MSFT at 450 on 2026-11-15 (bought at 400 in October: short
    /// term), and 10 VTI at 150 on 2026-02-01, bought as 5 at 100 on 2023-01-10 and 5 at 120 on 2023-03-10 (long term).
    /// </summary>
    [SetUp]
    public void CreateFile() => this.file = new SampleFile(AddTaxData);

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    [AvaloniaTest]
    public void TaxReportTotalsTheTaxCategoriesOfTheYear()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new TaxReport(app.Money));

        Assert.That(pane.Writer!.Lines, Is.EqualTo(new[]
        {
            "Tax Report For Financial Year 2026", "Currency USD", "Tax Categories",
            "Short Term Capital Gains and Losses", "Long Term Capital Gains and Losses",
            "Generated for " + DateTime.Now.ToLongDateString(),
        }));
        string[] texts = MainWindowDriver.Texts(pane);
        Assert.That(After(texts, "Sales Tax"), Is.EqualTo("$8.25"));
        // interest is grouped by account; 2025's 5.00 is left out
        Assert.That(texts, Does.Contain("Interest income"), "the tax category's header row");
        Assert.That(After(texts, "Checking"), Is.EqualTo("$22.34"));
        // an expense category is reported positive, grouped by payee
        Assert.That(texts, Does.Contain("Cash charity contributions"));
        Assert.That(After(texts, "Red Cross"), Is.EqualTo("$100.00"));
        Assert.That(texts, Does.Contain("Total dividend income"));
        Assert.That(After(texts, "Brokerage"), Is.EqualTo("$30.00"));
        // W-2 categories too, paycheck splits included, grouped by payee
        Assert.That(texts, Is.SupersetOf(new[] { "Salary", "Employer", "$4,000.00", "Federal withholding", "$250.00", "State withholding", "$50.00" }));
        Assert.That(texts.SkipWhile(t => t != "Federal withholding").Skip(1).Take(2), Is.EqualTo(new[] { "Employer", "$250.00" }));
    }

    [AvaloniaTest]
    public void TaxReportShowsShortAndLongTermCapitalGains()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new TaxReport(app.Money));
        List<string> texts = MainWindowDriver.Texts(pane).ToList();

        int shortTerm = texts.IndexOf("Short Term Capital Gains and Losses");
        int longTerm = texts.IndexOf("Long Term Capital Gains and Losses");
        Assert.That(shortTerm, Is.GreaterThan(0));
        Assert.That(longTerm, Is.GreaterThan(shortTerm));

        // 4 MSFT bought at 400 on 2026-10-02, sold at 450 on 2026-11-15
        Assert.That(texts.GetRange(shortTerm, longTerm - shortTerm), Is.SupersetOf(new[]
        {
            "Microsoft", "4", Date(2026, 10, 2), "$400.00", "$1,600.00", Date(2026, 11, 15), "$450.00", "$1,800.00", "$200.00", "Total",
        }));
        Assert.That(texts[longTerm - 1], Is.EqualTo("$200.00"), "the short term total ends its table");

        // consolidated on the date acquired: one row per purchase of VTI
        List<string> longRows = texts.GetRange(longTerm, texts.Count - longTerm);
        Assert.That(longRows, Is.SupersetOf(new[] { Date(2023, 1, 10), Date(2023, 3, 10), "$500.00", "$600.00", "$250.00", "$150.00" }));
        Assert.That(longRows.Count(t => t == "Total Market"), Is.EqualTo(2));
        Assert.That(longRows, Does.Not.Contain("VARIOUS"));
        Assert.That(longRows[longRows.IndexOf("Total") + 1], Is.EqualTo("$400.00"), "the long term total");
    }

    [AvaloniaTest]
    public void ConsolidatingOnTheDateSoldMergesPurchases()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new TaxReport(app.Money));

        Option(pane, "ConsolidationPicker").SelectedItem = TaxReport.ConsolidationDateSold;
        WaitForRegeneration(pane, () => MainWindowDriver.Texts(pane).Contains("VARIOUS"));

        List<string> texts = MainWindowDriver.Texts(pane).ToList();
        List<string> longRows = texts.Skip(texts.IndexOf("Long Term Capital Gains and Losses")).ToList();
        Assert.That(longRows.Count(t => t == "Total Market"), Is.EqualTo(1));
        // the core's consolidation (as in the WPF app) drops the cost basis of purchases made on different dates
        int row = longRows.IndexOf("Total Market");
        Assert.That(longRows.GetRange(row, 9), Is.EqualTo(new[]
        {
            "Total Market", "10", "VARIOUS", "$0.00", "$0.00", Date(2026, 2, 1), "$150.00", "$1,500.00", "$1,500.00",
        }));
    }

    [AvaloniaTest]
    public void InvestmentsOnlyLeavesOutBankTransactions()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new TaxReport(app.Money));
        Assert.That(MainWindowDriver.Texts(pane), Does.Contain("Interest income"));

        Option(pane, "ReportTypePicker").SelectedItem = TaxReport.ReportTypeInvestmentsOnly;
        WaitForRegeneration(pane, () => !MainWindowDriver.Texts(pane).Contains("Interest income"));

        string[] texts = MainWindowDriver.Texts(pane);
        Assert.That(texts, Does.Not.Contain("Cash charity contributions"));
        Assert.That(After(texts, "Brokerage"), Is.EqualTo("$30.00"), "the dividend stays");
    }

    [AvaloniaTest]
    public void PickingAnotherYearRegeneratesTheTaxReport()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new TaxReport(app.Money));
        ComboBox years = Option(pane, "FiscalYearPicker");
        Assert.That(years.Items.Cast<string>(), Is.EqualTo(new[] { "2026", "2025", "2024", "2023" }), "the years with transactions, latest first");
        Assert.That(years.SelectedItem, Is.EqualTo("2026"));

        years.SelectedItem = "2025";
        WaitForRegeneration(pane, () => pane.Writer!.Lines[0] == "Tax Report For Financial Year 2025");

        string[] texts = MainWindowDriver.Texts(pane);
        Assert.That(After(texts, "Checking"), Is.EqualTo("$5.00"));
        Assert.That(After(texts, "Sales Tax"), Is.EqualTo("$0.00"));
        Assert.That(texts, Does.Not.Contain("Microsoft"), "no sales in 2025");
        Assert.That(texts, Does.Not.Contain("Red Cross"));
    }

    [AvaloniaTest]
    public void TaxReportFollowsTheFiscalYear()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        // a fiscal year starting in July: FY 2026 is July 2025 to June 2026
        TaxReport report = new TaxReport(app.Money, fiscalYearStart: 6);
        Assert.That(report.StartDate, Is.EqualTo(new DateTime(2025, 7, 1)));
        Assert.That(report.EndDate, Is.EqualTo(new DateTime(2026, 7, 1)));

        ReportView pane = app.ShowReport(report);
        Assert.That(pane.Writer!.Lines[0], Is.EqualTo("Tax Report For Financial Year 2025"));
        Assert.That(Option(pane, "FiscalYearPicker").SelectedItem, Is.EqualTo("FY 2026"));
        Assert.That(After(MainWindowDriver.Texts(pane), "Checking"), Is.EqualTo("$27.34"), "December 2025 to June 2026");
    }

    [AvaloniaTest]
    public void TaxReportWithoutTaxCategoriesSaysSo()
    {
        using SampleFile plain = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(plain.Path);
        ReportView pane = app.ShowReport(new TaxReport(app.Money));
        Assert.That(pane.Writer!.Lines, Does.Contain("You have not associated any categories with tax categories."));
    }

    [AvaloniaTest]
    public void TaxReportExportsTxf()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        TaxReport report = new TaxReport(app.Money);
        ReportView pane = app.ShowReport(report);
        Assert.That(pane.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "ExportTxfButton"), Is.True);

        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txf");
        try
        {
            report.ExportTxf(path);
            string[] lines = File.ReadAllLines(path);
            Assert.That(lines[0], Is.EqualTo("V041"), "the TXF version header");
            string text = string.Join("\n", lines);
            // W-2 salary (paycheck splits included), grouped by payer, then its summary record
            Assert.That(text, Does.Contain("TD\nN460\nC1\nL1\n$4000\nXEmployer\n^"));
            Assert.That(text, Does.Contain("TS\nN287\nC1\nL1\n$22.34\nPChecking\n^"), "2026 interest only");
            Assert.That(text, Does.Contain("TD\nN280\nC1\nL1\n$-100\nXRed Cross\n^"));
            // the short-term MSFT sale: proceeds 1800, cost 1600
            string bought = new DateTime(2026, 10, 2).ToShortDateString(), sold = new DateTime(2026, 11, 15).ToShortDateString();
            Assert.That(text, Does.Contain($"TD\nN321\nC1\nL1\nP4 MSFT\nD{bought}\nD{sold}\n$1600\n$1800\n^"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaTest]
    public void W2ReportSumsPaycheckSplitsByTaxCategory()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new W2Report(app.Money));

        Assert.That(pane.Writer!.Lines, Does.Contain("W2 Tax Report For Financial Year 2026"));
        Assert.That(pane.Writer.Lines, Does.Contain("Form W-2"));
        Assert.That(pane.Writer.Lines, Does.Contain("Form Schedule B"));
        Assert.That(pane.Writer.Lines, Does.Contain("Form Schedule A"));
        string[] texts = MainWindowDriver.Texts(pane);
        // Salary and Bonus are both W-2 salary: an expandable total
        Assert.That(After(texts, "Salary"), Is.EqualTo("4,000"));
        Assert.That(After(texts, "    Salary"), Is.EqualTo("3,000"));
        Assert.That(After(texts, "    Bonus"), Is.EqualTo("1,000"));
        Assert.That(After(texts, "Federal withholding"), Is.EqualTo("-250"));
        Assert.That(After(texts, "State withholding"), Is.EqualTo("-50"));
        Assert.That(After(texts, "Interest income"), Is.EqualTo("22"));
        Assert.That(After(texts, "Cash charity contributions"), Is.EqualTo("-100"));
        Assert.That(app.Get<Button>("ExpandAllButton").IsVisible, Is.True);
        Assert.That(VisibleTexts(pane), Does.Not.Contain("    Bonus"), "the categories behind a total start collapsed");
    }

    [AvaloniaTest]
    public void W2ReportTotalLinksToItsTransactions()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new W2Report(app.Money));

        TextBlock link = pane.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "-250" && t.Cursor != null);
        Point at = link.TranslatePoint(new Point(link.Bounds.Width / 2, link.Bounds.Height / 2), app.Window)!.Value;
        app.Window.MouseMove(at);
        app.Window.MouseDown(at, MouseButton.Left);
        app.Window.MouseUp(at, MouseButton.Left);
        MainWindowDriver.Settle();

        Assert.That(app.Caption, Is.EqualTo("Taxes:Federal"));
        Transaction paycheck = app.Rows.Single();
        Assert.That(paycheck.Amount, Is.EqualTo(700m));
    }

    [AvaloniaTest]
    public void PickingAnotherYearRegeneratesTheW2Report()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = app.ShowReport(new W2Report(app.Money));
        ComboBox years = Option(pane, "FiscalYearPicker");
        Assert.That(years.SelectedItem, Is.EqualTo("2026"), "the latest year with transactions");

        years.SelectedItem = "2025";
        WaitForRegeneration(pane, () => pane.Writer!.Lines[0] == "W2 Tax Report For Financial Year 2025");

        string[] texts = MainWindowDriver.Texts(pane);
        Assert.That(After(texts, "Salary"), Is.EqualTo("2,500"));
        Assert.That(texts, Does.Not.Contain("Federal withholding"));
        Assert.That(After(texts, "Interest income"), Is.EqualTo("5"));

        years.SelectedItem = "2024";
        WaitForRegeneration(pane, () => pane.Writer!.Lines[0] == "W2 Tax Report For Financial Year 2024");
        Assert.That(pane.Writer!.Lines, Does.Contain(
            "You have not associated any of your categories with Tax Categories.  See the Category Properties dialog for more information."));
    }

    private static void AddTaxData(MoneyData m)
    {
        Account checking = m.Accounts.FindAccount("Checking");
        Account brokerage = m.Accounts.FindAccount("Brokerage");
        Category salary = m.Categories.GetOrCreateCategory("Salary", CategoryType.Income);
        salary.TaxRefNum = 460;
        Category bonus = m.Categories.GetOrCreateCategory("Bonus", CategoryType.Income);
        bonus.TaxRefNum = 460;
        Category federal = m.Categories.GetOrCreateCategory("Taxes:Federal", CategoryType.Expense);
        federal.TaxRefNum = 461;
        Category state = m.Categories.GetOrCreateCategory("Taxes:State", CategoryType.Expense);
        state.TaxRefNum = 464;
        Category interest = m.Categories.GetOrCreateCategory("Interest", CategoryType.Income);
        interest.TaxRefNum = 287;
        Category charity = m.Categories.GetOrCreateCategory("Gifts:Charity", CategoryType.Expense);
        charity.TaxRefNum = 280;
        Category dividends = m.Categories.GetOrCreateCategory("Dividends", CategoryType.Income);
        dividends.TaxRefNum = 286;
        Category groceries = m.Categories.GetOrCreateCategory("Food:Groceries", CategoryType.Expense);

        Transaction Add(Account a, string date, string? payee, Category? c, decimal amount)
        {
            Transaction t = m.Transactions.NewTransaction(a);
            t.Date = DateTime.Parse(date, CultureInfo.InvariantCulture);
            t.Payee = payee == null ? null : m.Payees.FindPayee(payee, true);
            t.Category = c;
            t.Amount = amount;
            m.Transactions.AddTransaction(t);
            return t;
        }

        Transaction paycheck = Add(checking, "2026-06-15", "Employer", m.Categories.Split, 700m);
        foreach ((Category c, decimal amount) in new[] { (bonus, 1000m), (federal, -250m), (state, -50m) })
        {
            Split s = paycheck.NonNullSplits.AddSplit();
            s.Category = c;
            s.Amount = amount;
        }
        Add(checking, "2025-12-15", "Employer", salary, 2500m);

        Add(checking, "2026-03-31", "Bank", interest, 12.34m);
        Add(checking, "2026-06-30", "Bank", interest, 10m);
        Add(checking, "2025-12-15", "Bank", interest, 5m);
        Add(checking, "2026-04-01", "Red Cross", charity, -100m);
        Add(checking, "2026-05-01", "Market", groceries, -108.25m).SalesTax = 8.25m;

        Security msft = m.Securities.FindSymbol("MSFT", false);
        Security vti = m.Securities.FindSymbol("VTI", true);
        Transaction Trade(string date, InvestmentType type, Security security, decimal units, decimal price, decimal amount, Category? c = null)
        {
            Transaction t = Add(brokerage, date, "Broker", c, amount);
            t.InvestmentType = type;
            t.InvestmentSecurity = security;
            t.InvestmentUnits = units;
            t.InvestmentUnitPrice = price;
            return t;
        }
        Add(brokerage, "2023-01-01", "Deposit", null, 1100m);
        Trade("2023-01-10", InvestmentType.Buy, vti, 5, 100, -500m);
        Trade("2023-03-10", InvestmentType.Buy, vti, 5, 120, -600m);
        Trade("2026-02-01", InvestmentType.Sell, vti, 10, 150, 1500m);
        Trade("2026-11-15", InvestmentType.Sell, msft, 4, 450, 1800m);
        Trade("2026-11-10", InvestmentType.Dividend, msft, 0, 0, 30m, dividends);
    }

    private static string Date(int year, int month, int day) => new DateTime(year, month, day).ToShortDateString();

    /// <summary>The text right after <paramref name="label"/> (the next cell of its row).</summary>
    private static string After(string[] texts, string label)
    {
        int i = Array.IndexOf(texts, label);
        Assert.That(i, Is.GreaterThanOrEqualTo(0), $"'{label}' is in the report");
        return i + 1 < texts.Length ? texts[i + 1] : string.Empty;
    }

    private static ComboBox Option(ReportView pane, string name)
        => pane.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == name);

    private static void WaitForRegeneration(ReportView pane, Func<bool> done)
    {
        MainWindowDriver.WaitUntil(() => pane.Generating.IsCompleted && done());
        MainWindowDriver.Settle();
        Assert.That(done(), Is.True, "the report was generated again");
    }

    private static string[] VisibleTexts(ReportView pane)
        => pane.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty).ToArray();
}
