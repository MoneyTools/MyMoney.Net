using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;
using MyMoney.App.Charts;
using MyMoney.App.Reports;
using MyMoney.App.Views;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Taxes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>
/// The retirement plan: projections checked against hand calculations with the WPF formulas and the 2026 tax tables
/// (single: standard deduction 16,100, 10% to 12,400, 12% to 50,400, 22% to 105,700; married: 32,200, 10% to 24,800,
/// 12% to 100,800; long term gains 0% to 49,450; Washington: no income tax, gains over 278,000 only), and its options.
/// The sample file's brokerage holds 10 MSFT bought at 400.00 and priced 450.00 (its cash is left out, as in WPF).
/// </summary>
public class RetirementPlanReportTests
{
    [AvaloniaTest]
    public void GrowsTheAssetsAndTaxesSocialSecurity()
    {
        using SampleFile file = new SampleFile(m => AddIra(m, 100000m));
        MainWindowDriver app = new MainWindowDriver(file.Path);
        RetirementPlanState state = new RetirementPlanState
        {
            CurrentAge = 64,
            RetirementAge = 65,
            GraduationAge = 66,
            DesiredAnnualIncome = 0,
            SocialSecurityAmount = 2000,
            SocialSecurityAge = 65,
        };
        RetirementPlanReport report = new RetirementPlanReport(app.Money, Cache(app), state);
        ReportView pane = app.ShowReport(report);

        Assert.That(pane.Writer!.Lines, Is.EqualTo(new[]
        {
            "Retirement Plan as of " + DateTime.Today.ToString("D"),
            "Currency USD",
            "Net worth at age 66",
            "Income - adjusted for inflation",
            "Taxes paid to get this income",
            "Roth Simulation with different years",
            "Generated for " + DateTime.Today.ToLongDateString(),
        }));

        // 5% a year: the IRA's 100,000 is 105,000 at 65 and 110,250 at 66, MSFT's 4,500 is 4,725 then 4,961.25
        BarChart networth = Chart(pane, "NetWorthChart");
        Assert.That(Values(networth, "Tax Deferred"), Is.EqualTo(new[] { 105000.0, 110250.0 }).Within(0.001));
        Assert.That(Values(networth, "Taxable"), Is.EqualTo(new[] { 4725.0, 4961.25 }).Within(0.001));
        Assert.That(networth.Data!.Series[0].Values.Select(v => v.Label), Is.EqualTo(new[] { "65", "66" }), "charted from the retirement age");

        // 65: 24,000 of social security, 85% of it taxed on top of it, brackets up 3%: 12% of (28,300 - 12,772) + 10% of the
        // remaining 4,872 = 2,350.56. 66: 24,600 (2.5% COLA), brackets up 6.09%: 12% of (29,410 - 13,155.16) + 10% of
        // 4,655.16 = 2,416.0968
        BarChart taxes = Chart(pane, "TaxesChart");
        Assert.That(Values(taxes, "Income Tax"), Is.EqualTo(new[] { 2350.56, 2416.0968 }).Within(0.001));
        Assert.That(Values(Chart(pane, "IncomeChart"), "Social Security Income"), Is.EqualTo(new[] { 24000 - 2350.56, 24600 - 2416.0968 }).Within(0.001));
        Assert.That(Values(taxes, "State Taxes"), Is.EqualTo(new[] { 0.0, 0.0 }), "no income tax in Washington");

        string[] texts = MainWindowDriver.Texts(pane);
        AssertRow(texts, "Assets remaining at age 66", "$115,211"); // 110,250 + 4,961.25
        AssertRow(texts, "    Taxable assets", "$4,961");
        AssertRow(texts, "    Tax deferred assets", "$110,250");
        AssertRow(texts, "Total taxes paid during retirement", "$4,767"); // 2,350.56 + 2,416.10
        Assert.That(texts, Does.Not.Contain("    Tax free assets"));
        Assert.That(report.TotalTaxes, Is.EqualTo(4766.6568m).Within(0.0001m));
    }

    [AvaloniaTest]
    public void GrossesUpTaxDeferredWithdrawalsToPayTheirTax()
    {
        using SampleFile file = new SampleFile(m => AddIra(m, 1000000m));
        MainWindowDriver app = new MainWindowDriver(file.Path);
        RetirementPlanState state = new RetirementPlanState { CurrentAge = 65, RetirementAge = 65, GraduationAge = 65, DesiredAnnualIncome = 100000 };
        RetirementPlanReport report = new RetirementPlanReport(app.Money, Cache(app), state);
        ReportView pane = app.ShowReport(report);

        // MSFT sold first (4,500, a 500 gain: no tax), then 95,500 from the IRA: tax on 79,400 is 1,240 + 4,560 + 6,380 =
        // 12,180, itself withdrawn and taxed at 22%: 12,180 / 0.78 = 15,615.38 withdrawn, all of it tax
        decimal tax = FederalTaxes.Load().GetIncomeTax(TaxFilingStatus.Single, 0, 95500);
        Assert.That(tax, Is.EqualTo(12180m).Within(0.01m));
        decimal grossUp = tax / 0.78m;
        Assert.That(report.TotalTaxes, Is.EqualTo(grossUp).Within(0.001m));

        BarChart income = Chart(pane, "IncomeChart");
        Assert.That(Values(income, "Taxable Income"), Is.EqualTo(new[] { 4500.0 }).Within(0.001));
        Assert.That(Values(income, "Tax Deferred Income"), Is.EqualTo(new[] { 95500.0 }).Within(0.001));
        Assert.That(Values(income, "Extra Income to pay taxes"), Is.EqualTo(new[] { (double)grossUp }).Within(0.001));

        string[] texts = MainWindowDriver.Texts(pane);
        // 1,000,000 - 95,500 - 15,615.38 = 888,884.62 in the IRA. As in WPF, the taxable balance is only recomputed when
        // a year ends with growth, so the last year's sales still count: plus the 4,500 of MSFT
        AssertRow(texts, "    Tax deferred assets", "$888,885");
        AssertRow(texts, "    Taxable assets", "$4,500");
        AssertRow(texts, "Assets remaining at age 65", "$893,385");
        AssertRow(texts, "Total taxes paid during retirement", "$15,615");
    }

    [AvaloniaTest]
    public void ConvertsToRothAndComparesConversionYears()
    {
        using SampleFile file = new SampleFile(m => AddIra(m, 100000m));
        MainWindowDriver app = new MainWindowDriver(file.Path);
        RetirementPlanState state = new RetirementPlanState
        {
            CurrentAge = 65,
            RetirementAge = 65,
            GraduationAge = 66,
            DesiredAnnualIncome = 0,
            TaxDeferredStrategy = RetirementPlanReport.TaxDeferredStrategyRoth,
            TaxDeferredStrategyYears = 1,
            TaxDeferredStrategyAge = 65,
        };
        RetirementPlanReport report = new RetirementPlanReport(app.Money, Cache(app), state);
        ReportView pane = app.ShowReport(report);

        // 100,000 converted at 65: tax on 83,900 is 1,240 + 4,560 + 7,370 = 13,170, paid with the 4,500 of MSFT then
        // 8,670 of the new Roth money, leaving 91,330.0022, which grows 5% by 66: 95,896.50
        Assert.That(Values(Chart(pane, "NetWorthChart"), "Tax Free"), Is.EqualTo(new[] { 91330.0022, 95896.5023 }).Within(0.001));
        Assert.That(Values(Chart(pane, "TaxesChart"), "Income Tax"), Is.EqualTo(new[] { 13169.9978, 0 }).Within(0.001));
        string[] texts = MainWindowDriver.Texts(pane);
        AssertRow(texts, "Assets remaining at age 66", "$95,897");
        AssertRow(texts, "    Taxable assets", "$0");
        AssertRow(texts, "    Tax free assets", "$95,897");
        Assert.That(texts, Does.Not.Contain("    Tax deferred assets"));
        AssertRow(texts, "Total taxes paid during retirement", "$13,170");

        // 0 years (no conversion) keeps all 104,500 untaxed, grown to 109,725; 1 year is the plan above
        BarChart roth = Chart(pane, "RothChart");
        Assert.That(roth.Stacked, Is.False);
        Assert.That(roth.Data!.Series[0].Values.Select(v => v.Label), Is.EqualTo(Enumerable.Range(0, 16).Select(i => i.ToString())));
        Assert.That(Values(roth, "Networth").Take(2), Is.EqualTo(new[] { 109725.0, 95896.5023 }).Within(0.001));
        Assert.That(Values(roth, "Taxes").Take(2), Is.EqualTo(new[] { 0.0, 13169.9978 }).Within(0.001));
    }

    [AvaloniaTest]
    public void AddsTheSpousalBenefitOnceTheSpouseStarts()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        RetirementPlanState state = new RetirementPlanState
        {
            TaxFilingStatus = TaxFilingStatus.Married,
            CurrentAge = 67,
            SpouseAge = 65,
            RetirementAge = 67,
            GraduationAge = 69,
            DesiredAnnualIncome = 0,
            SocialSecurityAmount = 3000,
            SocialSecurityAge = 67,
            SocialSecuritySpouseAge = 67,
            SocialSecuritySpouseAmount = 0,
            SocialSecurityCola = 0,
            TaxBracketInflationRate = 0,
        };
        ReportView pane = app.ShowReport(new RetirementPlanReport(app.Money, Cache(app), state));

        // 36,000 a year; at 69 the spouse is 67 and adds half of the 3,000: 54,000. Then 85% of it is taxed on top:
        // 12% of (54,000 + 45,900 - 32,200 - 24,800) + 10% of 3,000 = 5,448
        double[] net = Values(Chart(pane, "IncomeChart"), "Social Security Income");
        double[] tax = Values(Chart(pane, "TaxesChart"), "Income Tax");
        Assert.That(net.Zip(tax, (n, t) => n + t), Is.EqualTo(new[] { 36000.0, 36000.0, 54000.0 }).Within(0.001));
        Assert.That(tax[2], Is.EqualTo(5448.0).Within(0.001));
    }

    [AvaloniaTest]
    public void WorksWithoutInvestmentsOrTransactions()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);

        // no transactions: nothing to simulate
        ReportView pane = app.ShowReport(new RetirementPlanReport(new MoneyData(), null));
        string[] texts = MainWindowDriver.Texts(pane);
        AssertRow(texts, "Assets remaining at age 95", "$0");
        AssertRow(texts, "Total taxes paid during retirement", "$0");
        Assert.That(texts, Does.Not.Contain("    Taxable assets"));
        Assert.That(Chart(pane, "NetWorthChart").Data!.ColumnCount, Is.Zero);

        // a checking account only: social security is the only income. At 67 brackets are up 6.09%: 12% of the 85% taxed
        // (30,600) all falls in the 12% bracket: 3,672
        MoneyData money = new MoneyData();
        Account checking = money.Accounts.AddAccount("Checking");
        checking.Type = AccountType.Checking;
        Transaction t = money.Transactions.NewTransaction(checking);
        t.Date = new DateTime(2026, 11, 1);
        t.Amount = 1000m;
        money.Transactions.AddTransaction(t);
        RetirementPlanReport report = new RetirementPlanReport(money, null, new RetirementPlanState { CurrentAge = 65, GraduationAge = 67 });
        pane = app.ShowReport(report);
        texts = MainWindowDriver.Texts(pane);
        AssertRow(texts, "Assets remaining at age 67", "$0");
        AssertRow(texts, "    Taxable assets", "$0");
        AssertRow(texts, "Total taxes paid during retirement", "$3,672");
        Assert.That(app.Get<Control>("TaxDeferredStrategy").IsEffectivelyVisible, Is.False, "no tax-deferred account: no strategy");
    }

    [AvaloniaTest]
    public void OptionsRegenerateTheReportAndAreSaved()
    {
        using SampleFile file = new SampleFile(m => AddIra(m, 100000m));
        MainWindowDriver app = new MainWindowDriver(file.Path);
        string folder = Path.Combine(Path.GetDirectoryName(file.Path)!, "Reports");
        RetirementPlanReport report = new RetirementPlanReport(app.Money, Cache(app)) { StateFolder = folder };
        ReportView pane = app.ShowReport(report);
        Assert.That(pane.Writer!.Lines, Does.Contain("Net worth at age 95"));
        Assert.That(app.Get<Control>("SpouseAge").IsEffectivelyVisible, Is.False, "single: no spouse");
        Assert.That(app.Get<Control>("TaxDeferredStrategy").IsEffectivelyVisible, Is.True, "there is an IRA");
        Assert.That(app.Get<Control>("TaxDeferredStrategyYears").IsEffectivelyVisible, Is.False, "no strategy yet");

        app.Get<NumericUpDown>("GraduationAge").Value = 90;
        MainWindowDriver.WaitUntil(() => pane.Writer!.Lines.Contains("Net worth at age 90") && pane.Generating.IsCompleted);
        Assert.That(pane.Writer!.Lines, Does.Contain("Net worth at age 90"));
        Assert.That(Chart(pane, "NetWorthChart").Data!.Series[0].Values.Last().Label, Is.EqualTo("90"));

        ReportWriter previous = pane.Writer!;
        app.Get<NumericUpDown>("RateOfReturn").Value = 7;
        MainWindowDriver.WaitUntil(() => pane.Writer != previous && pane.Generating.IsCompleted);
        Assert.That(report.State.InvestmentRateOfReturn, Is.EqualTo(0.07m));

        app.Get<ComboBox>("TaxFilingStatus").SelectedItem = TaxFilingStatus.Married;
        Assert.That(app.Get<Control>("SpouseAge").IsEffectivelyVisible, Is.True);
        app.Get<ComboBox>("TaxDeferredStrategy").SelectedItem = RetirementPlanReport.TaxDeferredStrategyRoth;
        Assert.That(app.Get<Control>("TaxDeferredStrategyYears").IsEffectivelyVisible, Is.True);
        MainWindowDriver.Settle(300);
        MainWindowDriver.WaitUntil(() => pane.Generating.IsCompleted);

        RetirementPlanState saved = RetirementPlanState.Load(folder);
        Assert.That(saved.GraduationAge, Is.EqualTo(90));
        Assert.That(saved.InvestmentRateOfReturn, Is.EqualTo(0.07m));
        Assert.That(saved.TaxFilingStatus, Is.EqualTo(TaxFilingStatus.Married));
        Assert.That(saved.TaxDeferredStrategy, Is.EqualTo(RetirementPlanReport.TaxDeferredStrategyRoth));
    }

    [AvaloniaTest]
    public void StackingRedrawsWithoutSimulatingAgain()
    {
        using SampleFile file = new SampleFile(m => AddIra(m, 100000m));
        MainWindowDriver app = new MainWindowDriver(file.Path);
        RetirementPlanReport report = new RetirementPlanReport(app.Money, Cache(app));
        ReportView pane = app.ShowReport(report);
        ReportWriter writer = pane.Writer!;
        Assert.That(report.Charts.Select(c => c.Stacked), Is.EqualTo(new[] { true, true, true, false }));

        app.Get<CheckBox>("StackedBars").IsChecked = false;
        MainWindowDriver.Settle();
        Assert.That(pane.Writer, Is.SameAs(writer));
        Assert.That(report.Charts.Select(c => c.Stacked), Is.All.False);
        Assert.That(report.State.Stacked, Is.False);
    }

    [AvaloniaTest]
    public void RemembersTheSocialSecurityAmountOfEachAge()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        RetirementPlanReport report = new RetirementPlanReport(app.Money, Cache(app));
        app.ShowReport(report);
        NumericUpDown age = app.Get<NumericUpDown>("SocialSecurityAge");
        NumericUpDown amount = app.Get<NumericUpDown>("SocialSecurityAmount");

        age.Value = 62;
        amount.Value = 2000;
        age.Value = 70;
        amount.Value = 4000;
        age.Value = 62;
        Assert.That(amount.Value, Is.EqualTo(2000m));
        Assert.That(report.State.SocialSecurityAmount, Is.EqualTo(2000m));
        age.Value = 70;
        Assert.That(amount.Value, Is.EqualTo(4000m));
        MainWindowDriver.WaitUntil(() => app.Get<ReportView>("ReportPane").Generating.IsCompleted);
    }

    [Test]
    public void ReadsTheWpfStateFile()
    {
        string folder = Path.Combine(Path.GetTempPath(), "MyMoneyAppTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            // what the WPF XmlSerializer writes for RetirementPlanReport.RetirementPlanState
            File.WriteAllText(Path.Combine(folder, RetirementPlanState.FileName), """
                <?xml version="1.0" encoding="utf-8"?>
                <RetirementPlanState xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
                  <Source>Disk</Source>
                  <ReportDate>2026-12-01T00:00:00-08:00</ReportDate>
                  <InvestmentRateOfReturn>0.06</InvestmentRateOfReturn>
                  <InflationRate>0.03</InflationRate>
                  <DesiredAnnualIncome>150000</DesiredAnnualIncome>
                  <CurrentAge>58</CurrentAge>
                  <SpouseAge>56</SpouseAge>
                  <TaxFilingStatus>Married</TaxFilingStatus>
                  <TaxFilingState>Oregon</TaxFilingState>
                  <RetirementAge>62</RetirementAge>
                  <GraduationAge>92</GraduationAge>
                  <TaxDeferredStrategy>Roth Conversion</TaxDeferredStrategy>
                  <TaxDeferredStrategyYears>8</TaxDeferredStrategyYears>
                  <TaxDeferredStrategyAge>63</TaxDeferredStrategyAge>
                  <SocialSecurityAmount>3500</SocialSecurityAmount>
                  <SocialSecurityAge>70</SocialSecurityAge>
                  <SocialSecuritySpouseAge>67</SocialSecuritySpouseAge>
                  <SocialSecuritySpouseAmount>1200</SocialSecuritySpouseAmount>
                  <SocialSecurityCola>0.02</SocialSecurityCola>
                  <TaxBracketInflationRate>0.025</TaxBracketInflationRate>
                  <SocialSecurityAmounts>
                    <SocialSecurityAmount><Age>62</Age><Amount>2400</Amount></SocialSecurityAmount>
                    <SocialSecurityAmount><Age>70</Age><Amount>3500</Amount></SocialSecurityAmount>
                  </SocialSecurityAmounts>
                  <Stacked>false</Stacked>
                </RetirementPlanState>
                """);
            RetirementPlanState state = RetirementPlanState.Load(folder);
            Assert.That(state.InvestmentRateOfReturn, Is.EqualTo(0.06m));
            Assert.That(state.TaxFilingStatus, Is.EqualTo(TaxFilingStatus.Married));
            Assert.That(state.TaxFilingState, Is.EqualTo("Oregon"));
            Assert.That(state.TaxDeferredStrategy, Is.EqualTo(RetirementPlanReport.TaxDeferredStrategyRoth));
            Assert.That(state.SocialSecuritySpouseAmount, Is.EqualTo(1200m));
            Assert.That(state.FindSocialSecurityAmount(62), Is.EqualTo(2400m));
            Assert.That(state.Stacked, Is.False);

            // missing or unreadable: the WPF defaults
            File.WriteAllText(Path.Combine(folder, RetirementPlanState.FileName), "not xml");
            RetirementPlanState defaults = RetirementPlanState.Load(folder);
            Assert.That(defaults.DesiredAnnualIncome, Is.EqualTo(200000m));
            Assert.That(defaults.GraduationAge, Is.EqualTo(95));
            Assert.That(RetirementPlanState.Load(null).TaxFilingState, Is.EqualTo("WA"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Adds a tax-deferred IRA holding <paramref name="cash"/> in cash.</summary>
    private static void AddIra(MoneyData m, decimal cash)
    {
        Account ira = m.Accounts.AddAccount("IRA");
        ira.Type = AccountType.Retirement;
        ira.TaxStatus = TaxStatus.TaxDeferred;
        Transaction deposit = m.Transactions.NewTransaction(ira);
        deposit.Date = new DateTime(2026, 10, 1);
        deposit.Amount = cash;
        m.Transactions.AddTransaction(deposit);
    }

    private static StockQuoteCache Cache(MainWindowDriver app) => app.Get<TransactionsView>("Transactions").QuoteCache!;

    private static BarChart Chart(ReportView pane, string name)
        => pane.GetVisualDescendants().OfType<BarChart>().Single(c => c.Name == name);

    private static double[] Values(BarChart chart, string series)
        => chart.Data!.Series.Single(s => s.Name == series).Values.Select(v => v.Value).ToArray();

    /// <summary>Asserts <paramref name="caption"/> is followed by <paramref name="amount"/>.</summary>
    private static void AssertRow(string[] texts, string caption, string amount)
    {
        int index = Array.IndexOf(texts, caption);
        Assert.That(index, Is.GreaterThanOrEqualTo(0), $"no row {caption}");
        Assert.That(texts[index + 1], Is.EqualTo(amount), caption);
    }
}
