using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Utilities;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// The investment portfolio: a summary by security type with a pie chart, then each type's holdings by security with
/// their purchases (expandable). Ported from the WPF PortfolioReport, for one account or every investment account.
/// </summary>
public sealed class PortfolioReport : Report
{
    private readonly StockQuoteCache cache;
    private readonly Random rand = new Random(Environment.TickCount);
    private CostBasisCalculator calc = null!;
    private decimal totalMarketValue;
    private decimal totalGainLoss;

    public PortfolioReport(MoneyData money, StockQuoteCache cache, Account? account = null)
        : base(money)
    {
        this.cache = cache;
        this.Account = account;
    }

    /// <summary>The account reported on, or null for every investment account.</summary>
    public Account? Account { get; }

    /// <summary>The security type group drilled into from the pie chart, if any.</summary>
    public SecurityGroup? SelectedGroup { get; set; }

    public override bool HasReportDate => true;

    /// <summary>Raised when a security's name is clicked.</summary>
    public event EventHandler<Security>? SecuritySelected;

    public override async Task Generate(ReportWriter writer)
    {
        if (this.ReportDate == DateTime.MinValue)
        {
            this.ReportDate = DateTime.Now;
        }
        this.calc = new CostBasisCalculator(this.Money, this.ReportDate);
        if (this.SelectedGroup != null)
        {
            // the report date may have changed: recompute the group
            bool found = false;
            foreach (SecurityGroup group in this.calc.GetHoldingsBySecurityType(this.SelectedGroup.Filter))
            {
                if (group.Type == this.SelectedGroup.Type)
                {
                    group.TaxStatus = this.SelectedGroup.TaxStatus;
                    group.Filter = this.SelectedGroup.Filter;
                    this.SelectedGroup = group;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                this.SelectedGroup.Purchases.Clear();
                this.SelectedGroup.Date = this.ReportDate;
            }
        }

        string heading;
        if (this.SelectedGroup != null)
        {
            heading = "Investment Portfolio - " + GetTaxStatusPrefix(this.SelectedGroup.TaxStatus) + GetSecurityTypeCaption(this.SelectedGroup.Type);
        }
        else if (this.Account != null)
        {
            heading = "Investment Portfolio Summary for " + this.Account.Name;
            if (!string.IsNullOrEmpty(this.Account.AccountId))
            {
                heading += " (" + this.Account.AccountId + ")";
            }
        }
        else
        {
            heading = "Investment Portfolio Summary";
        }
        writer.WriteHeading(heading);
        this.WriteCurrencyHeading(writer, this.DefaultCurrency);
        if (this.ReportDate.Date != DateTime.Today)
        {
            writer.WriteSubHeading("As of " + this.ReportDate.Date.AddDays(-1).ToLongDateString());
        }

        this.totalMarketValue = 0;
        this.totalGainLoss = 0;

        // the outer table: the summary on the left, the pie chart on the right
        writer.StartTable();
        writer.StartColumnDefinitions();
        writer.WriteColumnDefinition("Auto", 100, double.MaxValue);
        writer.WriteColumnDefinition("Auto", 100, double.MaxValue);
        writer.EndColumnDefinitions();
        writer.StartRow();
        writer.StartCell();

        writer.StartTable();
        writer.StartColumnDefinitions();
        writer.WriteColumnDefinition("30", 30, 30);
        foreach (double minWidth in new double[] { 300, 100, 100 })
        {
            writer.WriteColumnDefinition("Auto", minWidth, double.MaxValue);
        }
        writer.EndColumnDefinitions();

        List<ChartValue> data = [];
        if (this.Account == null)
        {
            if (this.SelectedGroup != null)
            {
                await this.WriteSummary(writer, data, this.SelectedGroup.TaxStatus, null, false, false);
            }
            else
            {
                await this.WriteSummary(writer, data, TaxStatus.TaxFree, a => a.IsTaxFree && a.IsInvestmentAccount, true, false);
                await this.WriteSummary(writer, data, TaxStatus.TaxDeferred, a => a.IsTaxDeferred && a.IsInvestmentAccount, true, false);
                await this.WriteSummary(writer, data, TaxStatus.Taxable, a => !a.IsTaxDeferred && !a.IsTaxFree && a.IsInvestmentAccount, true, false);
            }
        }
        else
        {
            Account account = this.Account;
            await this.WriteSummary(writer, data, TaxStatus.Any, a => a == account, false, true);
        }

        this.WriteHeaderRow(writer, "Total", this.GetFormattedNormalizedAmount(this.totalMarketValue), this.GetFormattedNormalizedAmount(this.totalGainLoss));
        writer.EndTable();
        writer.EndCell();

        PieChart chart = new PieChart
        {
            Margin = new Avalonia.Thickness(20, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            ToolTipText = v => v.Label + "\n" + v.Value.ToString("C0"),
        };
        foreach (ChartValue value in data)
        {
            chart.Values.Add(value);
        }
        chart.SliceClicked += this.OnSliceClicked;
        writer.StartCell();
        writer.WriteElement(chart);
        writer.EndCell();
        writer.EndTable();

        this.totalMarketValue = 0;
        this.totalGainLoss = 0;
        if (this.SelectedGroup != null)
        {
            await this.WriteDetails(writer, this.SelectedGroup.TaxStatus, this.SelectedGroup);
        }
        else
        {
            Account? only = this.Account;
            List<SecuritySale> pending = new List<SecuritySale>(this.calc.GetPendingSales(a => a == only));
            if (pending.Count > 0)
            {
                writer.WriteSubHeading("Pending Sales");
                foreach (SecuritySale sale in pending)
                {
                    writer.WriteParagraph(string.Format("Pending sale of {1} units of '{2}' from account '{0}' recorded on {3}",
                        sale.Account.Name, sale.UnitsSold, sale.Security.Name, sale.DateSold.ToShortDateString()));
                }
            }

            if (only == null)
            {
                await this.WriteDetails(writer, TaxStatus.TaxFree, a => a.IsTaxFree && a.IsInvestmentAccount);
                await this.WriteDetails(writer, TaxStatus.TaxDeferred, a => a.IsTaxDeferred && a.IsInvestmentAccount);
                await this.WriteDetails(writer, TaxStatus.Taxable, a => !a.IsTaxFree && !a.IsTaxDeferred && a.IsInvestmentAccount);
            }
            else
            {
                await this.WriteDetails(writer, only.TaxStatus, a => a == only);
            }
        }

        this.WriteTrailer(writer, this.ReportDate);
    }

    private void OnSliceClicked(object? sender, ChartValue slice)
    {
        if (slice.UserData is SecurityGroup group && group != this.SelectedGroup)
        {
            SecurityGroup? previous = this.SelectedGroup;
            this.SelectedGroup = group;
            this.DrillDown(() => this.SelectedGroup = previous);
        }
    }

    private static string GetSecurityTypeCaption(SecurityType type) => type switch
    {
        SecurityType.Bond => "Bonds",
        SecurityType.MutualFund => "Mutual Funds",
        SecurityType.Equity => "Equities",
        SecurityType.MoneyMarket => "Money Market",
        SecurityType.ETF => "Exchange Traded Funds",
        SecurityType.Reit => "Reits",
        SecurityType.Futures => "Futures",
        SecurityType.Private => "Private Investments",
        _ => string.Empty,
    };

    private static string GetTaxStatusPrefix(TaxStatus status) => status switch
    {
        TaxStatus.Taxable => "Taxable ",
        TaxStatus.TaxDeferred => "Tax Deferred ",
        TaxStatus.TaxFree => "Tax Free ",
        _ => string.Empty,
    };

    private void WriteSummaryRow(ReportWriter writer, Color color, string col1, string col2, string? col3)
    {
        writer.StartRow();
        writer.StartCell();
        writer.WriteElement(new Rectangle { Width = 20, Height = 16, Fill = new SolidColorBrush(color) });
        writer.EndCell();
        writer.StartCell();
        writer.WriteParagraph(col1);
        writer.EndCell();
        writer.StartCell();
        writer.WriteNumber(col2);
        writer.EndCell();
        if (col3 != null)
        {
            writer.StartCell();
            writer.WriteNumber(col3);
            writer.EndCell();
        }
        writer.EndRow();
    }

    private void WriteHeaderRow(ReportWriter writer, string col1, string col2, string? col3)
    {
        writer.StartHeaderRow();
        writer.StartCell(1, 2);
        writer.WriteParagraph(col1);
        writer.EndCell();
        writer.StartCell();
        writer.WriteNumber(col2);
        writer.EndCell();
        if (col3 != null)
        {
            writer.StartCell();
            writer.WriteNumber(col3);
            writer.EndCell();
        }
        writer.EndHeaderRow();
    }

    private async Task WriteSummary(ReportWriter writer, List<ChartValue> data, TaxStatus taxStatus, Predicate<Account>? filter, bool subtotal, bool includeCashBalance)
    {
        bool wroteSectionHeader = false;
        string prefix = GetTaxStatusPrefix(taxStatus);
        string caption = prefix + "Investments";
        decimal totalSectionMarketValue = 0;
        decimal totalSectionGainValue = 0;
        int rowCount = 0;

        IList<SecurityGroup> groups = this.SelectedGroup != null
            ? this.calc.RegroupBySecurity(this.SelectedGroup)
            : this.calc.GetHoldingsBySecurityType(filter);

        foreach (SecurityGroup securityGroup in groups)
        {
            decimal marketValue = 0;
            decimal gainLoss = 0;
            securityGroup.TaxStatus = taxStatus; // inherited from the accounts filtered here
            securityGroup.Filter = filter;
            SecurityType type = securityGroup.Type;
            int count = 0;
            decimal price = 0;
            Security? previous = null;
            bool hasPrice = false;
            foreach (SecurityPurchase purchase in securityGroup.Purchases)
            {
                if (purchase.UnitsRemaining.RoundToNearestCent() > 0)
                {
                    if (!hasPrice || purchase.Security != previous)
                    {
                        hasPrice = true;
                        price = await this.cache.GetSecurityMarketPrice(this.ReportDate, purchase.Security);
                        previous = purchase.Security;
                    }
                    decimal value = purchase.FuturesFactor * purchase.UnitsRemaining * price;
                    marketValue += value;
                    gainLoss += value - purchase.TotalCostBasis;
                    count++;
                }
            }

            if (taxStatus == TaxStatus.TaxFree)
            {
                gainLoss = 0;
            }

            if (count > 0)
            {
                if (!wroteSectionHeader)
                {
                    this.WriteHeaderRow(writer, caption, "Market Value", "Taxable Gains");
                    wroteSectionHeader = true;
                }

                Color color = this.GetRandomColor();
                caption = securityGroup.Security != null && this.SelectedGroup != null
                    ? securityGroup.Security.Name
                    : prefix + Security.GetSecurityTypeCaption(type);

                data.Add(new ChartValue
                {
                    Value = (double)marketValue.RoundToNearestCent(),
                    Label = caption,
                    Color = color,
                    UserData = securityGroup,
                });

                if (securityGroup.Security == null && this.SelectedGroup != null)
                {
                    caption = "    " + Security.GetSecurityTypeCaption(type);
                }
                this.WriteSummaryRow(writer, color, caption, this.GetFormattedNormalizedAmount(marketValue), this.GetFormattedNormalizedAmount(gainLoss));
                rowCount++;
            }

            totalSectionMarketValue += marketValue;
            totalSectionGainValue += gainLoss;
        }

        if (includeCashBalance && filter != null)
        {
            decimal cashBalance = this.Money.GetCashBalanceNormalized(this.ReportDate, filter);
            Color color = this.GetRandomColor();
            data.Add(new ChartValue { Value = (double)cashBalance.RoundToNearestCent(), Label = "Cash", Color = color });
            this.WriteSummaryRow(writer, color, "Cash", this.GetFormattedNormalizedAmount(cashBalance), string.Empty);
            rowCount++;
            totalSectionMarketValue += cashBalance;
        }

        if (wroteSectionHeader && subtotal && rowCount > 1)
        {
            this.WriteSummaryRow(writer, Colors.Transparent, "    SubTotal", this.GetFormattedNormalizedAmount(totalSectionMarketValue), this.GetFormattedNormalizedAmount(totalSectionGainValue));
        }

        this.totalMarketValue += totalSectionMarketValue;
        this.totalGainLoss += totalSectionGainValue;
    }

    private async Task WriteDetails(ReportWriter writer, TaxStatus status, Predicate<Account> filter)
    {
        foreach (SecurityGroup group in this.calc.GetHoldingsBySecurityType(filter))
        {
            group.TaxStatus = status; // inherited from the accounts filtered here
            await this.WriteDetails(writer, status, group);
        }
    }

    private async Task WriteDetails(ReportWriter writer, TaxStatus status, SecurityGroup securityTypeGroup)
    {
        decimal marketValue = 0;
        decimal costBasis = 0;
        decimal gainLoss = 0;
        bool foundSecuritiesInGroup = false;
        string caption = GetTaxStatusPrefix(status) + Security.GetSecurityTypeCaption(securityTypeGroup.Type);

        foreach (SecurityGroup group in this.calc.RegroupBySecurity(securityTypeGroup))
        {
            foreach (SecurityPurchase purchase in group.Purchases)
            {
                // only report the group if it has some units left in it
                if (purchase.UnitsRemaining > 0)
                {
                    if (!foundSecuritiesInGroup)
                    {
                        foundSecuritiesInGroup = true;
                        writer.WriteSubHeading(caption);
                        writer.StartTable();
                        writer.StartColumnDefinitions();
                        // expander, date acquired, description, symbol, quantity, price, market value, unit cost, cost basis, gain/loss, %
                        foreach (double minWidth in new double[] { 20, 80, 300, 100, 100, 100, 100, 100, 100, 100, 50 })
                        {
                            writer.WriteColumnDefinition("Auto", minWidth, double.MaxValue);
                        }
                        writer.EndColumnDefinitions();
                        WriteRowHeaders(writer);
                    }
                    break;
                }
            }
            if (foundSecuritiesInGroup)
            {
                (marketValue, costBasis, gainLoss) = await this.WriteSecurities(writer, group.Purchases, marketValue, costBasis, gainLoss);
            }
        }

        if (foundSecuritiesInGroup)
        {
            writer.StartFooterRow();
            this.WriteRow(writer, true, true, FontWeight.Bold, null, "Total", string.Empty, null, null, marketValue, null, costBasis, gainLoss);
            writer.EndFooterRow();
            writer.EndTable();
        }
    }

    /// <summary>Writes the securities in <paramref name="bySecurity"/> as an expandable group: a total row, then each purchase.</summary>
    private async Task<(decimal, decimal, decimal)> WriteSecurities(ReportWriter writer, IList<SecurityPurchase> bySecurity, decimal totalMarketValue, decimal totalCostBasis, decimal totalGainLoss)
    {
        if (bySecurity.Count == 0)
        {
            return (totalMarketValue, totalCostBasis, totalGainLoss);
        }

        decimal marketValue = 0;
        decimal costBasis = 0;
        decimal gainLoss = 0;
        decimal currentQuantity = 0;
        decimal price = 0;
        bool priceFound = false;
        Security? current = null;
        Security? previous = null;

        foreach (SecurityPurchase purchase in bySecurity)
        {
            current = purchase.Security;
            if (!priceFound || current != previous)
            {
                priceFound = true;
                price = await this.cache.GetSecurityMarketPrice(this.ReportDate, purchase.Security);
                previous = current;
            }
            costBasis += purchase.TotalCostBasis;
            // a zero cost basis is counted in the market value, not as a (misleading) gain
            decimal value = purchase.FuturesFactor * purchase.UnitsRemaining * price;
            marketValue += value;
            gainLoss += purchase.CostBasisPerUnit == 0 ? 0 : value - purchase.TotalCostBasis;
            currentQuantity += purchase.UnitsRemaining.RoundToNearestCent();
        }

        if (current == null || currentQuantity == 0)
        {
            return (totalMarketValue, totalCostBasis, totalGainLoss);
        }

        totalMarketValue += marketValue;
        totalCostBasis += costBasis;
        totalGainLoss += gainLoss;

        writer.StartExpandableRowGroup();
        decimal averageUnitPrice = currentQuantity == 0 ? 0 : costBasis / currentQuantity;
        this.WriteRow(writer, false, false, FontWeight.Bold, null, current.Name, current.Symbol, currentQuantity, price, marketValue, averageUnitPrice, costBasis, gainLoss, current);

        foreach (SecurityPurchase purchase in bySecurity)
        {
            current = purchase.Security;
            if (!priceFound || current != previous)
            {
                priceFound = true;
                price = await this.cache.GetSecurityMarketPrice(this.ReportDate, purchase.Security);
                previous = current;
            }
            marketValue = purchase.FuturesFactor * purchase.UnitsRemaining * price;
            gainLoss = purchase.CostBasisPerUnit == 0 ? 0 : marketValue - purchase.TotalCostBasis;
            this.WriteRow(writer, false, false, FontWeight.Normal, purchase.DatePurchased, purchase.Security.Name, purchase.Security.Symbol,
                purchase.UnitsRemaining, price, marketValue, purchase.CostBasisPerUnit, purchase.TotalCostBasis, gainLoss, purchase.Security);
        }

        writer.EndExpandableRowGroup();
        return (totalMarketValue, totalCostBasis, totalGainLoss);
    }

    private static void WriteRowHeaders(ReportWriter writer)
    {
        writer.StartHeaderRow();
        writer.StartCell(); // the expander column
        writer.EndCell();
        foreach (string header in new[] { "Date Acquired", "Description", "Symbol" })
        {
            writer.StartCell();
            writer.WriteParagraph(header);
            writer.EndCell();
        }
        foreach (string header in new[] { "Quantity", "Price", "Market Value", "Unit Cost", "Cost Basis", "Gain/Loss", "%" })
        {
            writer.StartCell();
            writer.WriteNumber(header);
            writer.EndCell();
        }
        writer.EndHeaderRow();
    }

    private void WriteRow(ReportWriter writer, bool expandable, bool header, FontWeight weight, DateTime? acquired, string description, string symbol,
        decimal? quantity, decimal? price, decimal marketValue, decimal? unitCost, decimal costBasis, decimal gainLoss, Security? link = null)
    {
        if (!header)
        {
            writer.StartRow();
        }
        if (expandable)
        {
            writer.StartCell();
            writer.EndCell();
        }

        writer.StartCell();
        if (acquired.HasValue)
        {
            writer.WriteParagraph(acquired.Value.ToShortDateString(), FontStyle.Normal, weight, null);
        }
        writer.EndCell();

        writer.StartCell();
        if (link != null)
        {
            writer.WriteHyperlink(description, FontStyle.Normal, weight, () => this.SecuritySelected?.Invoke(this, link));
        }
        else
        {
            writer.WriteParagraph(description, FontStyle.Normal, weight, null);
        }
        writer.EndCell();

        writer.StartCell();
        writer.WriteParagraph(symbol);
        writer.EndCell();

        void Number(decimal? value, string format)
        {
            writer.StartCell();
            if (value.HasValue)
            {
                writer.WriteNumber(value.Value.ToString(format));
            }
            writer.EndCell();
        }
        Number(quantity, "N2");
        Number(price, "N2");
        Number(marketValue, "N2");
        Number(unitCost, "N2");
        Number(costBasis, "N2");
        Number(gainLoss, "N2");
        Number(costBasis == 0 ? 0 : gainLoss / costBasis * 100, "N0");

        if (!header)
        {
            writer.EndRow();
        }
    }

    private Color GetRandomColor()
        => Color.FromRgb((byte)this.rand.Next(80, 200), (byte)this.rand.Next(80, 200), (byte)this.rand.Next(80, 200));
}
