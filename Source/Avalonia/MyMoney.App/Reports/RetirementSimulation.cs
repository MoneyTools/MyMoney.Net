using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using MyMoney.App.Charts;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Taxes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// Simulates retirement year by year, from the current age to the graduation age: investments grow, income is drawn
/// (dividends, required minimum distributions, social security, then taxable, tax-deferred and tax-free assets) and taxes
/// are paid on it. Ported from the WPF RetirementPlanReport's Simulation class, formulas unchanged.
/// </summary>
internal sealed class RetirementSimulation
{
    // what each chart value is, shown in its tooltip
    internal const string ChartValueTaxable = "Taxable";
    internal const string ChartValueTaxDeferred = "Tax Deferred";
    internal const string ChartValueTaxFree = "Tax Free";
    internal const string ChartValueSocialSecurity = "Social Security";
    internal const string ChartValueDividends = "Dividends";
    internal const string ChartValueGross = "Gross up";
    internal const string ChartValueIncomeTaxes = "Income Tax";
    internal const string ChartValueCapitalGainsTaxes = "Capital Gains Tax";
    internal const string ChartValueStateTaxes = "State Tax";
    internal const string ChartValueTaxes = "Taxes";
    internal const string ChartValueAssets = "Networth";

    private static readonly Color TaxableColor = Colors.Green;
    private static readonly Color TaxFreeColor = Colors.LightGreen;
    private static readonly Color TaxDeferredColor = Colors.SeaGreen;
    private static readonly Color TaxableIncomeColor = Color.FromRgb(0xf0, 0x66, 0x00);
    private static readonly Color TaxFreeIncomeColor = Color.FromRgb(0xDA, 0x80, 0x21);
    private static readonly Color TaxDeferredIncomeColor = Color.FromRgb(0xF4, 0xA9, 0x01);
    private static readonly Color DividendIncomeColor = Color.FromRgb(0xB5, 0x93, 0x2F);
    private static readonly Color SocialSecurityIncomeColor = Colors.Yellow;
    private static readonly Color GrossIncomeColor = Color.FromRgb(0xB6, 0x49, 0x00);
    private static readonly Color IncomeTaxColor = Color.FromRgb(0xFE, 0x77, 0x6C);
    private static readonly Color CapitalGainsTaxColor = Color.FromRgb(0xD3, 0x45, 0x5B);
    private static readonly Color StateTaxColor = Color.FromRgb(0xA0, 0x25, 0x1C);
    private static readonly Color RothAssetsColor = Colors.Green;
    private static readonly Color RothTaxColor = Color.FromRgb(0xf0, 0x66, 0x00);

    private readonly MoneyData money;
    private readonly RetirementPlanState state;
    private readonly StockQuoteCache? cache;
    private readonly Func<decimal, decimal> normalize;
    private readonly StateData stateTaxRates;
    private RetirementFunds? funds;
    private CostBasisCalculator? calc;
    private decimal rmdAge;

    /// <summary>
    /// Prepares a simulation of <paramref name="state"/>; <paramref name="normalize"/> converts amounts to the report
    /// currency and <paramref name="stateTaxRates"/> are the filing state's taxes.
    /// </summary>
    public RetirementSimulation(MoneyData money, RetirementPlanState state, StockQuoteCache? cache, Func<decimal, decimal> normalize, StateData stateTaxRates)
    {
        this.money = money;
        this.state = state;
        this.cache = cache;
        this.normalize = normalize;
        this.stateTaxRates = stateTaxRates;

        // the RMD age is 75 for those born in 1960 or later, 73 before
        int born = DateTime.Now.Year - state.CurrentAge;
        this.rmdAge = born >= 1960 ? 75 : 73;
    }

    public ChartDataSeries TaxDeferredSeries { get; } = new ChartDataSeries("Tax Deferred") { XAxisLabel = "Age" };

    public ChartDataSeries TaxableSeries { get; } = new ChartDataSeries("Taxable") { XAxisLabel = "Age" };

    public ChartDataSeries TaxFreeSeries { get; } = new ChartDataSeries("Tax Free") { XAxisLabel = "Age" };

    public ChartDataSeries DividendIncomeSeries { get; } = new ChartDataSeries("Dividend Income") { XAxisLabel = "Age" };

    public ChartDataSeries TaxableIncomeSeries { get; } = new ChartDataSeries("Taxable Income") { XAxisLabel = "Age" };

    public ChartDataSeries TaxDeferredIncomeSeries { get; } = new ChartDataSeries("Tax Deferred Income") { XAxisLabel = "Age" };

    public ChartDataSeries TaxFreeIncomeSeries { get; } = new ChartDataSeries("Tax Free Income") { XAxisLabel = "Age" };

    public ChartDataSeries SocialSecurityIncomeSeries { get; } = new ChartDataSeries("Social Security Income") { XAxisLabel = "Age" };

    public ChartDataSeries GrossIncomeSeries { get; } = new ChartDataSeries("Extra Income to pay taxes") { XAxisLabel = "Age" };

    public ChartDataSeries IncomeTaxSeries { get; } = new ChartDataSeries("Income Tax") { XAxisLabel = "Age" };

    public ChartDataSeries CapitalGainsTaxSeries { get; } = new ChartDataSeries("Capital Gains Taxes") { XAxisLabel = "Age" };

    public ChartDataSeries StateTaxSeries { get; } = new ChartDataSeries("State Taxes") { XAxisLabel = "Age" };

    public ChartDataSeries RothAssetsSeries { get; } = new ChartDataSeries("Networth") { XAxisLabel = "Year" };

    public ChartDataSeries RothTaxSeries { get; } = new ChartDataSeries("Taxes") { XAxisLabel = "Year" };

    /// <summary>The options simulated.</summary>
    public RetirementPlanState State => this.state;

    /// <summary>The funds left at the graduation age (null when there are no transactions).</summary>
    public RetirementFunds? FinalFunds { get; private set; }

    /// <summary>The assets left at the graduation age.</summary>
    public decimal TotalAssets { get; private set; }

    /// <summary>The income and capital gains taxes paid during retirement (state taxes are charted, not totaled, as in WPF).</summary>
    public decimal TotalTaxes { get; private set; }

    /// <summary>
    /// Runs the plan with no tax-deferred strategy, then with a Roth conversion spread over 1 to 15 years starting at the
    /// retirement age, charting the assets left and the taxes paid by each.
    /// </summary>
    public async Task RunRothSimulation()
    {
        for (int i = 0; i <= 15; i++)
        {
            RetirementPlanState modified = this.state.Copy();
            if (i == 0)
            {
                modified.TaxDeferredStrategy = RetirementPlanReport.TaxDeferredStrategyNone;
            }
            else
            {
                modified.TaxDeferredStrategy = RetirementPlanReport.TaxDeferredStrategyRoth;
                modified.TaxDeferredStrategyYears = i;
            }
            modified.TaxDeferredStrategyAge = modified.RetirementAge; // start right away

            RetirementSimulation temp = new RetirementSimulation(this.money, modified, this.cache, this.normalize, this.stateTaxRates)
            {
                calc = this.calc,
                funds = this.funds,
                rmdAge = this.rmdAge,
            };
            await temp.Run();
            string label = i.ToString(System.Globalization.CultureInfo.CurrentCulture);
            this.RothAssetsSeries.Add(new ChartDataValue(label, (double)temp.TotalAssets, ChartValueAssets) { Color = RothAssetsColor });
            this.RothTaxSeries.Add(new ChartDataValue(label, (double)temp.TotalTaxes, ChartValueTaxes) { Color = RothTaxColor });
        }
    }

    /// <summary>Simulates each year from the current age to the graduation age.</summary>
    public async Task Run()
    {
        Transaction? first = this.money.Transactions.GetAllTransactionsByDate().FirstOrDefault();
        if (first == null)
        {
            return;
        }

        // the starting balances are expensive to compute, so the Roth simulations share them
        this.funds ??= await this.CalculatePortfolioBalance(this.state.ReportDate);

        decimal futureIncome = this.state.DesiredAnnualIncome;
        RetirementFunds funds = this.funds.Copy(); // the simulation changes its copy
        funds.StateTaxRates = this.stateTaxRates;
        this.FinalFunds = funds;

        this.TotalTaxes = 0;
        decimal conversionAmount = 0;
        decimal socialSecurity = this.state.SocialSecurityAmount;
        decimal spousalSocialSecurity = this.ComputeSpousalSocialSecurity();
        int spousalSocialSecurityAge = this.state.SocialSecuritySpouseAge;
        if (this.state.SocialSecuritySpouseAmount > 0)
        {
            // the spouse has their own social security and can start whenever they want
            spousalSocialSecurity = this.state.SocialSecuritySpouseAmount;
        }
        funds.SimulatedDate = DateTime.Today;
        funds.CreateSortedHoldings(this.calc!);

        for (int age = this.state.CurrentAge; age <= this.state.GraduationAge; age++)
        {
            decimal income = 0; // made to match the inflation adjusted futureIncome
            decimal socialSecurityIncome = 0;
            bool doingRothConversion = false;
            funds.Reset();

            if (age == this.state.TaxDeferredStrategyAge && this.state.TaxDeferredStrategy == RetirementPlanReport.TaxDeferredStrategyRoth)
            {
                // WPF bumps a years setting below 1 up to 1 (in its state); the copy here is left alone
                conversionAmount = funds.TaxDeferred / Math.Max(1, this.state.TaxDeferredStrategyYears);
            }

            if (age >= this.state.RetirementAge)
            {
                if (age >= this.state.TaxDeferredStrategyAge && this.state.TaxDeferredStrategy == RetirementPlanReport.TaxDeferredStrategyRoth)
                {
                    funds.ConvertToRoth(conversionAmount);
                    doingRothConversion = true;
                }
                decimal dividends = funds.EstimateDividends(this.calc!);
                if (dividends > 0)
                {
                    dividends = funds.PayDividendTaxes(dividends);
                    income += dividends;
                }

                string label = age.ToString(System.Globalization.CultureInfo.CurrentCulture);
                this.TaxableSeries.Add(new ChartDataValue(label, (double)funds.Taxable, ChartValueTaxable) { Color = TaxableColor });
                this.TaxFreeSeries.Add(new ChartDataValue(label, (double)funds.TaxFree, ChartValueTaxFree) { Color = TaxFreeColor });
                this.TaxDeferredSeries.Add(new ChartDataValue(label, (double)funds.TaxDeferred, ChartValueTaxDeferred) { Color = TaxDeferredColor });

                // where the income comes from, and how its taxes are paid
                if (funds.TaxDeferred > 0 && age >= this.rmdAge)
                {
                    // the required minimum distribution
                    decimal amount = funds.GetMinimumDistribution(age);
                    if (doingRothConversion)
                    {
                        amount -= conversionAmount;
                    }
                    if (amount > 0)
                    {
                        funds.TaxDeferred -= amount;
                        funds.TaxDeferredIncome += amount;
                        income += amount;
                        funds.PayIncomeTaxRecursively(amount);
                    }
                }

                if (age >= this.state.SocialSecurityAge)
                {
                    socialSecurityIncome = socialSecurity * 12;
                    if (this.state.TaxFilingStatus == TaxFilingStatus.Married)
                    {
                        int spouseAge = age + this.state.SpouseAge - this.state.CurrentAge;
                        if (spouseAge >= spousalSocialSecurityAge)
                        {
                            // once the spouse has started, COLA applies to their amount too
                            socialSecurityIncome += spousalSocialSecurity * 12;
                            spousalSocialSecurity *= 1 + this.state.SocialSecurityCola;
                        }
                    }
                    funds.BaseIncome += socialSecurityIncome;
                    income += socialSecurityIncome;
                    socialSecurity *= 1 + this.state.SocialSecurityCola;

                    // the taxes on social security are paid from it
                    socialSecurityIncome -= funds.CalcSocialSecurityTax(socialSecurityIncome);
                }

                if (income < futureIncome)
                {
                    // more from taxable assets
                    decimal amount = futureIncome - income;
                    (decimal amountSold, decimal gains) = funds.SellTaxableAmount(amount);
                    funds.TaxableIncome += amountSold;
                    income += amountSold;
                    if (gains > 0)
                    {
                        funds.PayCapitalGainsTaxRecursively(gains);
                    }
                }

                // then from tax-deferred assets (no early withdrawal penalty from 60)
                if (income < futureIncome && funds.TaxDeferred > 0 && age >= 60)
                {
                    decimal amount = futureIncome - income;
                    if (amount > funds.TaxDeferred)
                    {
                        amount = funds.TaxDeferred;
                    }
                    funds.TaxDeferred -= amount;
                    income += amount;
                    funds.TaxDeferredIncome += amount;
                    funds.PayIncomeTaxRecursively(amount);
                }

                if (income < futureIncome && funds.TaxFree > 0)
                {
                    // tax-free assets last, to maximize the tax-free inheritance
                    funds.WithdrawTaxFree(futureIncome - income);
                }

                this.TotalTaxes += funds.IncomeTaxes + funds.CapitalGainsTaxes;
                this.TaxableIncomeSeries.Add(new ChartDataValue(label, (double)funds.TaxableIncome, ChartValueTaxable) { Color = TaxableIncomeColor });
                this.TaxDeferredIncomeSeries.Add(new ChartDataValue(label, (double)funds.TaxDeferredIncome, ChartValueTaxDeferred) { Color = TaxDeferredIncomeColor });
                this.TaxFreeIncomeSeries.Add(new ChartDataValue(label, (double)funds.TaxFreeIncome, ChartValueTaxFree) { Color = TaxFreeIncomeColor });
                this.SocialSecurityIncomeSeries.Add(new ChartDataValue(label, (double)socialSecurityIncome, ChartValueSocialSecurity) { Color = SocialSecurityIncomeColor });
                this.GrossIncomeSeries.Add(new ChartDataValue(label, (double)funds.GrossUp, ChartValueGross) { Color = GrossIncomeColor });
                this.DividendIncomeSeries.Add(new ChartDataValue(label, (double)dividends, ChartValueDividends) { Color = DividendIncomeColor });

                this.IncomeTaxSeries.Add(new ChartDataValue(label, (double)funds.IncomeTaxes, ChartValueIncomeTaxes) { Color = IncomeTaxColor });
                this.CapitalGainsTaxSeries.Add(new ChartDataValue(label, (double)funds.CapitalGainsTaxes, ChartValueCapitalGainsTaxes) { Color = CapitalGainsTaxColor });
                this.StateTaxSeries.Add(new ChartDataValue(label, (double)funds.StateTaxes, ChartValueStateTaxes) { Color = StateTaxColor });

                futureIncome *= 1 + this.state.InflationRate;
            }

            if (age < this.state.GraduationAge)
            {
                funds.Appreciate(this.state.InvestmentRateOfReturn, this.state.TaxBracketInflationRate);
            }
            funds.SimulatedDate = funds.SimulatedDate.AddYears(1);
        }

        this.TotalAssets = funds.Taxable + funds.TaxDeferred + funds.TaxFree;
    }

    /// <summary>
    /// The spousal benefit: half the primary's full retirement age (67) amount, or 32.5% when the spouse starts at 62. The
    /// amount entered may be for another age, so the full retirement age amount is estimated from it.
    /// </summary>
    private decimal ComputeSpousalSocialSecurity()
    {
        int primaryAge = this.state.SocialSecurityAge;
        decimal primaryAmount = this.state.SocialSecurityAmount;
        if (primaryAge >= 67)
        {
            for (int age = Math.Min(70, primaryAge); age > 67; age--)
            {
                primaryAmount *= 0.93M; // 7% less per year
            }
        }
        else
        {
            for (int age = Math.Max(62, primaryAge); age < 67; age++)
            {
                primaryAmount *= 1.075M; // 7.5% more per year
            }
        }
        return this.state.SocialSecuritySpouseAge <= 62 ? primaryAmount * 0.325M : primaryAmount * 0.50M;
    }

    /// <summary>The cash and tax-deferred and tax-free holdings on <paramref name="date"/> (taxable holdings are sold one by one later).</summary>
    private async Task<RetirementFunds> CalculatePortfolioBalance(DateTime date)
    {
        this.calc ??= new CostBasisCalculator(this.money, date);
        RetirementFunds funds = new RetirementFunds
        {
            MarriedFilingJointly = this.state.TaxFilingStatus == TaxFilingStatus.Married,
        };

        foreach (Account account in this.money.Accounts.GetAccounts())
        {
            // the WPF condition, precedence included: only closed retirement accounts are left out
            if ((!account.IsClosed && account.Type == AccountType.Retirement) || account.Type == AccountType.Brokerage || account.Type == AccountType.MoneyMarket)
            {
                decimal cashBalance = this.money.GetCashBalanceNormalized(date, a => a == account);
                if (cashBalance > 0)
                {
                    if (account.IsTaxDeferred)
                    {
                        funds.TaxDeferred += cashBalance;
                    }
                    else if (account.IsTaxFree)
                    {
                        funds.TaxFree += cashBalance;
                    }
                    else
                    {
                        funds.Taxable += cashBalance;
                    }
                }
            }
        }

        foreach (AccountHoldings accountHolding in this.calc.GetAccountHoldings())
        {
            Account account = accountHolding.Account;
            if ((!account.IsClosed && account.Type == AccountType.Retirement) || account.Type == AccountType.Brokerage || account.Type == AccountType.MoneyMarket)
            {
                foreach (SecurityPurchase holding in accountHolding.GetHoldings())
                {
                    // taxable holdings are dealt with separately (sold one by one)
                    if (account.IsTaxDeferred || account.IsTaxFree)
                    {
                        decimal price = this.cache != null ? await this.cache.GetSecurityMarketPrice(date, holding.Security) : holding.Security.Price;
                        decimal value = this.normalize(holding.FuturesFactor * holding.UnitsRemaining * price);
                        if (account.IsTaxDeferred)
                        {
                            funds.TaxDeferred += value;
                        }
                        else
                        {
                            funds.TaxFree += value;
                        }
                    }
                }
            }
        }

        return funds;
    }
}

/// <summary>
/// The money of a retirement simulation: taxable holdings, tax-deferred and tax-free balances, and what was drawn and
/// paid in taxes during the simulated year. Ported from the WPF RetirementPlanReport.RetirementFunds.
/// </summary>
internal sealed class RetirementFunds
{
    // See https://www.finsyn.com/wp-content/uploads/2026/04/Required-Minimum-Distributions-Tables-Summary-Guide.pdf
    // The divisors start at 75, the age RMDs start for those born after 1960.
    private static readonly decimal[] RmdTable =
    [
        24.6M, 23.7M, 22.9M, 22.0M, 21.1M, 20.2M, 19.4M, 18.5M, 17.7M, 16.8M,
        16.0M, 15.2M, 14.4M, 13.7M, 12.9M, 12.2M, 11.5M, 10.8M, 10.1M, 9.5M,
        8.9M, 8.4M, 7.8M, 7.3M, 6.8M, 6.4M, 6.0M, 5.6M, 5.2M, 4.9M,
    ];

    private static readonly (decimal Rate, decimal Threshold)[] JointSocialBrackets =
    [
        (0.85M, 44000M),
        (0.50M, 32000M),
        (0.0M, 0M), // floor
    ];

    private static readonly (decimal Rate, decimal Threshold)[] SingleSocialBrackets =
    [
        (0.85M, 34000M),
        (0.50M, 25000M),
        (0.0M, 0M), // floor
    ];

    private List<SecurityPurchase> holdings = [];

    public RetirementFunds()
    {
        // each simulation inflates its own copy of the brackets
        this.FederalTaxes = FederalTaxes.Load();
    }

    public decimal Taxable { get; set; }

    public decimal TaxDeferred { get; set; }

    public decimal TaxFree { get; set; }

    public bool MarriedFilingJointly { get; set; }

    public int RmdAge { get; set; } = 75;

    public DateTime SimulatedDate { get; set; }

    public FederalTaxes FederalTaxes { get; }

    public StateData? StateTaxRates { get; set; }

    // what the simulated year has drawn and paid so far
    public decimal IncomeTaxes { get; set; }

    public decimal CapitalGains { get; set; }

    public decimal CapitalGainsTaxes { get; set; }

    public decimal BaseIncome { get; set; }

    public decimal StateTaxes { get; set; }

    public decimal TaxableIncome { get; set; }

    public decimal TaxDeferredIncome { get; set; }

    public decimal TaxFreeIncome { get; set; }

    public decimal GrossUp { get; set; }

    private TaxFilingStatus Status => this.MarriedFilingJointly ? TaxFilingStatus.Married : TaxFilingStatus.Single;

    private StateData StateRates => this.StateTaxRates ?? throw new InvalidOperationException("No state tax rates");

    /// <summary>Starts a new year (a capital loss is carried forward).</summary>
    public void Reset()
    {
        this.IncomeTaxes = 0;
        if (this.CapitalGains > 0)
        {
            this.CapitalGains = 0;
        }
        this.CapitalGainsTaxes = 0;
        this.BaseIncome = 0;
        this.StateTaxes = 0;
        this.TaxableIncome = 0;
        this.TaxDeferredIncome = 0;
        this.TaxFreeIncome = 0;
        this.GrossUp = 0;
    }

    /// <summary>A fresh copy of the balances (as WPF, the taxable amount is recomputed from the holdings).</summary>
    public RetirementFunds Copy() => new RetirementFunds
    {
        TaxDeferred = this.TaxDeferred,
        TaxFree = this.TaxFree,
        RmdAge = this.RmdAge,
        MarriedFilingJointly = this.MarriedFilingJointly,
    };

    /// <summary>A year of growth, and of tax bracket inflation.</summary>
    public void Appreciate(decimal investmentRateOfReturn, decimal taxBracketInflation)
    {
        this.TaxDeferred *= 1 + investmentRateOfReturn;
        this.TaxFree *= 1 + investmentRateOfReturn;
        foreach (SecurityPurchase holding in this.holdings)
        {
            holding.FuturePrice *= 1 + investmentRateOfReturn;
        }
        this.Taxable = this.ComputeTaxableHoldings();
        this.FederalTaxes.InflateBrackets(taxBracketInflation);
    }

    public decimal GetRmdFactor(int age)
    {
        if (age >= this.RmdAge)
        {
            int index = age - this.RmdAge;
            return index < RmdTable.Length ? RmdTable[index] : 4.9M;
        }
        return 0;
    }

    public decimal GetMinimumDistribution(int age)
    {
        decimal factor = this.GetRmdFactor(age);
        return factor == 0 ? 0 : this.TaxDeferred / factor;
    }

    /// <summary>
    /// Pays the federal and state income tax on <paramref name="income"/> by selling taxable assets, then tax-deferred
    /// ones (whose withdrawal is taxed too), then tax-free ones; then the capital gains tax of what was sold.
    /// </summary>
    public void PayIncomeTaxRecursively(decimal income)
    {
        TaxFilingStatus status = this.Status;
        decimal newCapitalGains = 0;
        decimal incomeTax = this.FederalTaxes.GetIncomeTax(status, this.BaseIncome, income);
        decimal stateTax = this.StateRates.GetIncomeTax(status, this.BaseIncome, income);
        this.StateTaxes += stateTax;
        this.IncomeTaxes += incomeTax;
        this.BaseIncome += income;
        incomeTax += stateTax;
        while (incomeTax > 0)
        {
            // taxable assets first, to convert as much tax-deferred money to Roth as possible
            (decimal amountSold, decimal gains) = this.SellTaxableAmount(incomeTax);
            this.CapitalGains += gains;
            newCapitalGains += gains;
            incomeTax -= amountSold;
            this.GrossUp += amountSold;
            if (amountSold > 0)
            {
                continue;
            }

            if (this.TaxDeferred > 0 && incomeTax > 0)
            {
                // this withdrawal is income too
                decimal amount = incomeTax;
                if (incomeTax > this.TaxDeferred)
                {
                    amount = this.TaxDeferred;
                }
                this.TaxDeferred -= amount;
                decimal ic = this.FederalTaxes.GetIncomeTax(status, this.BaseIncome, amount);
                // WPF taxes the original income again here (not the withdrawal); kept so the numbers match
                decimal st = this.StateRates.GetIncomeTax(status, this.BaseIncome, income);
                this.IncomeTaxes += ic;
                this.StateTaxes += st;
                this.BaseIncome += amount;
                this.GrossUp += amount;
                incomeTax += ic + st - amount;
                if (amount > 0)
                {
                    continue;
                }
            }

            if (this.TaxFree > 0 && incomeTax > 0)
            {
                incomeTax -= this.WithdrawTaxFree(incomeTax); // no tax on it
            }
            else if (incomeTax > 0)
            {
                break; // the taxes cannot be paid
            }
        }
        if (newCapitalGains > 0)
        {
            this.PayCapitalGainsTaxRecursively(newCapitalGains);
        }
    }

    /// <summary>Pays the federal and state capital gains tax on <paramref name="capitalGains"/> (all long term) by selling taxable assets.</summary>
    public void PayCapitalGainsTaxRecursively(decimal capitalGains)
    {
        TaxFilingStatus status = this.Status;
        decimal newCapitalGainsTax = this.FederalTaxes.GetCapitalGainsTax(status, this.CapitalGains, capitalGains);
        decimal stateTaxes = this.StateRates.GetCapitalGainsTax(status, this.BaseIncome, this.CapitalGains, capitalGains);
        this.CapitalGains += capitalGains;
        this.CapitalGainsTaxes += newCapitalGainsTax;
        this.StateTaxes += stateTaxes;
        newCapitalGainsTax += stateTaxes;
        while ((int)newCapitalGainsTax > 0)
        {
            (decimal amountSold, decimal gains) = this.SellTaxableAmount(newCapitalGainsTax);
            if (amountSold > 0)
            {
                // the sale has capital gains tax too
                newCapitalGainsTax -= amountSold;
                decimal capTax = this.FederalTaxes.GetCapitalGainsTax(status, this.CapitalGains, gains);
                decimal stateCapTaxes = this.StateRates.GetCapitalGainsTax(status, this.BaseIncome, this.CapitalGains, gains);
                newCapitalGainsTax += capTax + stateCapTaxes;
                this.CapitalGains += gains;
                this.GrossUp += amountSold;
                this.CapitalGainsTaxes += capTax;
                this.StateTaxes += stateCapTaxes;
            }
            else if (this.TaxFree > 0)
            {
                // WPF never got here and looped forever once the taxable assets were gone
                newCapitalGainsTax -= this.WithdrawTaxFree(newCapitalGainsTax);
            }
            else
            {
                break; // the taxes cannot be paid
            }
        }
    }

    /// <summary>Moves <paramref name="amountToConvert"/> from tax-deferred to tax-free assets and pays the income tax on it.</summary>
    public void ConvertToRoth(decimal amountToConvert)
    {
        if (this.TaxDeferred > 0)
        {
            decimal amount = amountToConvert;
            if (amount > this.TaxDeferred)
            {
                amount = this.TaxDeferred;
            }
            this.TaxDeferred -= amount;
            this.TaxFree += amount;
            this.PayIncomeTaxRecursively(amount);
            this.TaxDeferredIncome += amount;
        }
    }

    /// <summary>The federal tax on the taxable part of <paramref name="socialSecurityIncome"/> (https://www.aarp.org/social-security/faq/how-are-benefits-taxed).</summary>
    public decimal CalcSocialSecurityTax(decimal socialSecurityIncome)
    {
        decimal percentage = 0;
        foreach ((decimal rate, decimal threshold) in this.MarriedFilingJointly ? JointSocialBrackets : SingleSocialBrackets)
        {
            if (this.BaseIncome + socialSecurityIncome > threshold)
            {
                percentage = rate;
                break;
            }
        }

        decimal taxable = socialSecurityIncome * percentage;
        if (taxable > 0)
        {
            decimal tax = this.FederalTaxes.GetIncomeTax(this.Status, this.BaseIncome, taxable);
            this.IncomeTaxes += tax;
            return tax;
        }
        return 0;
    }

    /// <summary>
    /// Copies the taxable holdings that can be sold (ones with a symbol), estimates their dividend yields, and sorts them
    /// by cost basis ratio, highest first, so the sales with the least gain come first.
    /// </summary>
    public void CreateSortedHoldings(CostBasisCalculator calc)
    {
        this.holdings = [];
        foreach (AccountHoldings accountHolding in calc.GetAccountHoldings())
        {
            if (accountHolding.Account.IsTaxDeferred || accountHolding.Account.IsTaxFree)
            {
                continue;
            }
            foreach (SecurityPurchase holding in accountHolding.GetHoldings())
            {
                // private holdings are not easy to sell; worthless ones would divide by zero in the sort (WPF threw)
                if (holding.Security != null && holding.Security.HasSymbol && holding.FuturesFactor * holding.UnitsRemaining * holding.Security.Price != 0)
                {
                    this.holdings.Add(holding.Copy());
                }
            }
        }

        calc.ComputeEstimateDividendYield(this.holdings);

        this.holdings.Sort((a, b) =>
        {
            if (a.FutureCostBasisRatio == b.FutureCostBasisRatio)
            {
                return 0;
            }
            return a.FutureCostBasisRatio > b.FutureCostBasisRatio ? -1 : 1;
        });

        this.Taxable = this.ComputeTaxableHoldings();
    }

    /// <summary>Sells taxable holdings worth <paramref name="amount"/> (or all there are); returns the amount sold and its capital gains.</summary>
    public (decimal AmountSold, decimal Gains) SellTaxableAmount(decimal amount)
    {
        decimal covered = 0;
        decimal totalGains = 0;
        while (amount > 0)
        {
            bool found = false;
            bool sold = false;
            foreach (SecurityPurchase holding in this.holdings)
            {
                decimal unitsToSell = 0;
                if (holding.FutureMarketValue > 0)
                {
                    found = true;
                    unitsToSell = holding.FutureMarketValue < amount ? holding.UnitsRemaining : amount / holding.FuturePrice;
                }
                if (unitsToSell > 0)
                {
                    // sold at the price grown by the rate of return each year
                    SecuritySale sale = holding.Sell(this.SimulatedDate, unitsToSell, holding.FuturePrice);
                    totalGains += sale.TotalGain;
                    covered += sale.SaleProceeds;
                    amount -= sale.SaleProceeds;
                    sold = true;
                }
                if ((int)amount <= 0)
                {
                    break;
                }
            }
            if (!found || !sold)
            {
                // out of holdings, or a fraction of a cent too small to sell (WPF looped forever on that)
                break;
            }
        }
        return (covered, totalGains);
    }

    public decimal ComputeTaxableHoldings()
    {
        decimal total = 0;
        foreach (SecurityPurchase holding in this.holdings)
        {
            total += holding.FutureMarketValue;
        }
        return total;
    }

    public decimal EstimateDividends(CostBasisCalculator calc) => calc.ComputeEstimatedAnnualDividends(this.holdings);

    /// <summary>Pays the income tax on <paramref name="dividends"/> from them; returns what is left.</summary>
    public decimal PayDividendTaxes(decimal dividends)
    {
        decimal dividendTax = this.FederalTaxes.GetIncomeTax(this.Status, this.BaseIncome, dividends);
        this.IncomeTaxes += dividendTax;
        this.BaseIncome += dividends;
        return dividends - dividendTax;
    }

    /// <summary>Withdraws up to <paramref name="amount"/> of tax-free assets; returns the amount withdrawn.</summary>
    public decimal WithdrawTaxFree(decimal amount)
    {
        if (amount > this.TaxFree)
        {
            amount = this.TaxFree;
        }
        this.TaxFreeIncome += amount;
        this.TaxFree -= amount;
        return amount;
    }
}
