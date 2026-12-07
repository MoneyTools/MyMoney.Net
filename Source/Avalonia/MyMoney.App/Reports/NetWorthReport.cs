using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using MyMoney.App.Charts;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Utilities;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// The net worth statement, ported from the WPF NetWorthReport: cash, tax-deferred, tax-free and taxable assets and
/// liabilities with a total, a pie chart of the assets, and a bar chart of the net worth at each past year (filled in
/// the background). A row or slice drills into its group: the cash balances of a group of accounts, or (through
/// <see cref="PortfolioReport"/>) the holdings of a security type; a bar picks its date as the report date.
/// </summary>
public sealed class NetWorthReport : Report
{
    private readonly StockQuoteCache cache;
    private readonly Random rand = new Random(Environment.TickCount);
    private readonly byte minRandColor = 20;
    private readonly byte maxRandColor;
    private AccountGroup? accountGroup;
    private PortfolioReport? portfolio;
    private BarChart? historicalChart;

    /// <summary>Creates the report as of today, normalized to the default currency.</summary>
    public NetWorthReport(MoneyData money, StockQuoteCache cache)
        : base(money)
    {
        this.cache = cache;
        this.ReportDate = DateTime.Today;
        // darker random colors on a dark theme, so the white slice edges and text stand out
        this.maxRandColor = Application.Current?.ActualThemeVariant == ThemeVariant.Dark ? (byte)128 : (byte)200;
    }

    /// <inheritdoc />
    public override bool HasReportDate => true;

    /// <summary>The currency code amounts are shown in, or null or empty for the default currency.</summary>
    public string? NormalizedCurrency { get; set; }

    /// <summary>The group of accounts whose cash balances are shown (drilled into), if any.</summary>
    public AccountGroup? SelectedAccountGroup => this.accountGroup;

    /// <summary>The security type drilled into, if any (shown by an inner <see cref="PortfolioReport"/>).</summary>
    public SecurityGroup? SelectedSecurityGroup => this.portfolio?.SelectedGroup;

    /// <summary>The historical net worth chart of the last generation (null in a drill down).</summary>
    public BarChart? HistoricalChart => this.historicalChart;

    /// <summary>Completes when the historical net worth chart is filled in.</summary>
    public Task HistoryCompleted { get; private set; } = Task.CompletedTask;

    /// <summary>A currency picker (the WPF report panel's "normalize currency" row).</summary>
    public override Control? CreateOptions()
    {
        ComboBox picker = new ComboBox { Name = "CurrencyPicker", MinWidth = 90, VerticalAlignment = VerticalAlignment.Center };
        picker.Items.Add(string.Empty);
        foreach (CurrencyCode code in Enum.GetValues<CurrencyCode>())
        {
            picker.Items.Add(code.ToString());
        }
        picker.SelectedItem = this.NormalizedCurrency ?? string.Empty;
        picker.SelectionChanged += (_, _) =>
        {
            string? code = picker.SelectedItem as string;
            if (code != (this.NormalizedCurrency ?? string.Empty))
            {
                this.NormalizedCurrency = code;
                this.Regenerate();
            }
        };
        StackPanel options = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        options.Children.Add(new TextBlock { Text = "Currency", VerticalAlignment = VerticalAlignment.Center });
        options.Children.Add(picker);
        return options;
    }

    /// <inheritdoc />
    public override async Task Generate(ReportWriter writer)
    {
        this.historicalChart = null;
        this.SetDefaultCurrency(writer);

        if (this.portfolio != null)
        {
            this.portfolio.ReportDate = this.ReportDate;
            this.portfolio.DefaultCurrency = this.DefaultCurrency;
            await this.portfolio.Generate(writer);
            return;
        }
        if (this.accountGroup != null)
        {
            this.accountGroup.Date = this.ReportDate;
            this.WriteCashBalances(writer, this.accountGroup);
            return;
        }

        // the lock keeps background stock quote downloads from changing the cache while the report is generated
        using (this.cache.BeginLock())
        {
            await this.WriteStatement(writer);
        }
    }

    private void SetDefaultCurrency(ReportWriter writer)
    {
        string? code = this.NormalizedCurrency;
        if (!string.IsNullOrEmpty(code))
        {
            Currency? currency = this.Money.Currencies.FindCurrency(code);
            if (currency == null)
            {
                writer.WriteParagraph(string.Format("Currency {0} not found, please add it using View/Currencies", code),
                    FontStyle.Normal, FontWeight.Normal, Brushes.Salmon);
            }
            else
            {
                this.DefaultCurrency = currency;
            }
        }
        else
        {
            this.DefaultCurrency = this.Money.Currencies.DefaultCurrency;
        }
    }

    private async Task WriteStatement(ReportWriter writer)
    {
        writer.WriteHeading("Net Worth Statement as of " + this.ReportDate.ToString("D"));
        this.WriteCurrencyHeading(writer, this.DefaultCurrency);
        List<ChartValue> data = [];

        // the outer table: the summary on the left, the pie chart on the right
        writer.StartTable();
        writer.StartColumnDefinitions();
        writer.WriteColumnDefinition("450", 450, 450);
        writer.WriteColumnDefinition("620", 620, 620);
        writer.EndColumnDefinitions();
        writer.StartRow();
        writer.StartCell();

        writer.StartTable();
        writer.StartColumnDefinitions();
        writer.WriteColumnDefinition("30", 30, 30);
        writer.WriteColumnDefinition("300", 300, 300);
        writer.WriteColumnDefinition("Auto", 100, double.MaxValue);
        writer.EndColumnDefinitions();

        WriteHeader(writer, "Cash");

        decimal totalBalance = 0;
        bool hasTaxDeferred = false;
        bool hasTaxFree = false;
        foreach (Account a in this.Money.Accounts.GetAccounts(false))
        {
            hasTaxDeferred |= a.IsTaxDeferred;
            hasTaxFree |= a.IsTaxFree;
        }

        // non-investment cash is always shown; the other kinds of cash only when there is some
        Predicate<Account> bankAccountFilter = IsBankAccount;
        decimal balance = this.Money.GetCashBalanceNormalized(this.ReportDate, bankAccountFilter);
        AccountGroup cashGroup = new AccountGroup { Filter = bankAccountFilter, Date = this.ReportDate, Title = "Bank Account" };
        Color color = this.GetRandomColor();
        data.Add(new ChartValue { Label = "Cash", Value = (double)balance.RoundToNearestCent(), Color = color, UserData = cashGroup });
        this.WriteRow(writer, color, "Cash", balance, () => this.OnSelectCashGroup(cashGroup));
        totalBalance += balance;

        totalBalance += this.WriteCashRow(writer, data, "Investment Cash", "Investment Account", a => a.IsInvestmentAccount && !a.IsTaxDeferred && !a.IsTaxFree);
        totalBalance += this.WriteCashRow(writer, data, "Tax-Deferred Cash", "Tax-Deferred Account", a => a.IsInvestmentAccount && a.IsTaxDeferred);
        totalBalance += this.WriteCashRow(writer, data, "Tax-Free Cash", "Tax-Free Account", a => a.IsInvestmentAccount && a.IsTaxFree);

        bool hasNoneTypeTaxDeferred = false;
        if (hasTaxDeferred)
        {
            WriteHeader(writer, "Tax Deferred Assets");
            (decimal value, bool noneType) = await this.WriteSecurities(writer, data, TaxStatus.TaxDeferred, a => a.IsInvestmentAccount && a.IsTaxDeferred);
            totalBalance += value;
            hasNoneTypeTaxDeferred = noneType;
        }

        bool hasNoneTypeTaxFree = false;
        if (hasTaxFree)
        {
            WriteHeader(writer, "Tax Free Assets");
            (decimal value, bool noneType) = await this.WriteSecurities(writer, data, TaxStatus.TaxFree, a => a.IsInvestmentAccount && a.IsTaxFree);
            totalBalance += value;
            hasNoneTypeTaxFree = noneType;
        }

        WriteHeader(writer, "Taxable Assets");
        totalBalance += this.WriteLoanAccountRows(writer, data, false);
        totalBalance += this.WriteAssetAccountRows(writer, data);
        (decimal taxable, bool hasNoneType) = await this.WriteSecurities(writer, data, TaxStatus.Taxable, a => a.IsInvestmentAccount && !a.IsTaxDeferred && !a.IsTaxFree);
        totalBalance += taxable;

        // credit balances are not in the pie chart: liabilities among assets would be confusing
        WriteHeader(writer, "Liabilities");
        Predicate<Account> creditAccountFilter = a => a.Type == AccountType.Credit;
        balance = this.Money.GetCashBalanceNormalized(this.ReportDate, creditAccountFilter);
        totalBalance += balance;
        AccountGroup creditGroup = new AccountGroup { Filter = creditAccountFilter, Date = this.ReportDate, Title = "Credit Accounts" };
        this.WriteRow(writer, this.GetRandomColor(), "Credit", balance, () => this.OnSelectCashGroup(creditGroup));
        totalBalance += this.WriteLoanAccountRows(writer, data, true);

        writer.StartFooterRow();
        writer.StartCell(1, 2);
        writer.WriteParagraph("Total");
        writer.EndCell();
        writer.StartCell();
        writer.WriteNumber(this.GetFormattedNormalizedAmount(totalBalance));
        writer.EndCell();
        writer.EndFooterRow();
        writer.EndTable();
        writer.EndCell();

        writer.StartCell();
        writer.WriteElement(this.CreatePieChart(data));
        writer.EndCell();
        writer.EndRow();
        writer.EndTable();

        // the net worth at each past year, oldest first; this year's bar now, the others as they are computed
        Color barColor = this.GetRandomColor();
        ChartDataSeries history = new ChartDataSeries("Networth History");
        history.Add(new ChartDataValue
        {
            Label = this.ReportDate.Year.ToString(CultureInfo.CurrentCulture),
            Value = (double)this.GetNormalizedAmount(totalBalance),
            Color = barColor,
            UserData = this.ReportDate,
        });
        ChartData chartData = new ChartData { Title = "Networth History" };
        chartData.AddSeries(history);
        BarChart chart = this.CreateHistoryChart(chartData);
        this.historicalChart = chart;
        writer.WriteElement(chart);
        this.HistoryCompleted = this.PopulateHistoricalNetWorth(chart, history, barColor);

        if (hasNoneTypeTaxDeferred || hasNoneTypeTaxFree || hasNoneType)
        {
            writer.WriteParagraph("(*) One or more of your securities has no SecurityType, you can fix this using View/Securities",
                FontStyle.Italic, FontWeight.Normal, Brushes.Maroon);
        }

        this.WriteTrailer(writer, this.ReportDate);
    }

    /// <summary>Writes a row for the cash of the accounts <paramref name="filter"/> picks, if they have any; returns it.</summary>
    private decimal WriteCashRow(ReportWriter writer, List<ChartValue> data, string caption, string groupTitle, Predicate<Account> filter)
    {
        decimal balance = this.Money.GetCashBalanceNormalized(this.ReportDate, filter);
        if (balance == 0)
        {
            return 0;
        }
        AccountGroup group = new AccountGroup { Filter = filter, Date = this.ReportDate, Title = groupTitle };
        Color color = this.GetRandomColor();
        data.Add(new ChartValue { Label = caption, Value = (double)balance.RoundToNearestCent(), Color = color, UserData = group });
        this.WriteRow(writer, color, caption, balance, () => this.OnSelectCashGroup(group));
        return balance;
    }

    private PieChart CreatePieChart(List<ChartValue> data)
    {
        PieChart chart = new PieChart
        {
            Width = 400,
            Height = 400,
            Margin = new Thickness(20, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTipText = v => v.Label + "\n" + v.Value.ToString("C0"),
        };
        foreach (ChartValue value in data)
        {
            chart.Values.Add(value);
        }
        chart.SliceClicked += this.OnPieSliceClicked;
        return chart;
    }

    private BarChart CreateHistoryChart(ChartData data)
    {
        BarChart chart = new BarChart
        {
            Name = "NetWorthHistory",
            Width = 1280,
            Height = 400,
            Padding = new Thickness(20, 10, 100, 0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            Data = data,
            ToolTipGenerator = GenerateBarChartTip,
        };
        chart.ValueClicked += this.OnBarChartColumnClicked;
        MenuItem export = new MenuItem { Header = "Export..." };
        export.Click += async (_, _) => await this.ExportHistory(chart);
        chart.ContextMenu = new ContextMenu { ItemsSource = new[] { export } };
        return chart;
    }

    private static object GenerateBarChartTip(ChartDataValue value)
    {
        StackPanel tip = new StackPanel { Orientation = Orientation.Vertical };
        string date = value.UserData is DateTime d ? d.ToShortDateString() : value.Label;
        tip.Children.Add(new TextBlock { Text = date, FontWeight = FontWeight.Bold });
        tip.Children.Add(new TextBlock { Text = value.Value.ToString("C0") });
        return tip;
    }

    private void OnBarChartColumnClicked(object? sender, ChartDataValue value)
    {
        if (value.UserData is DateTime date && date != this.ReportDate)
        {
            DateTime previous = this.ReportDate;
            this.ReportDate = date;
            this.DrillDown(() => this.ReportDate = previous);
        }
    }

    /// <summary>Saves the history as CSV (Year,Value), as the WPF chart's "Export..." menu did.</summary>
    private async Task ExportHistory(BarChart chart)
    {
        ChartDataSeries? series = chart.Data?.Series.FirstOrDefault();
        if (series == null || TopLevel.GetTopLevel(chart)?.StorageProvider is not IStorageProvider storage)
        {
            return;
        }
        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Networth History",
            SuggestedFileName = "networth.csv",
            DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType("CSV files") { Patterns = ["*.csv"] }],
        });
        if (file == null)
        {
            return;
        }
        await using Stream stream = await file.OpenWriteAsync();
        await using StreamWriter writer = new StreamWriter(stream);
        await writer.WriteLineAsync("Year,Value");
        foreach (ChartDataValue value in series.Values.ToList())
        {
            await writer.WriteLineAsync($"{value.Label},{value.Value.ToString("0", CultureInfo.InvariantCulture)}");
        }
    }

    /// <summary>
    /// Adds a bar per year before the report date, back to the first transaction. The balances are computed off the UI
    /// thread (they walk every transaction); the bars are added on it.
    /// </summary>
    private async Task PopulateHistoricalNetWorth(BarChart chart, ChartDataSeries series, Color color)
    {
        Transaction? first = this.Money.Transactions.GetAllTransactionsByDate().FirstOrDefault();
        if (first == null)
        {
            return;
        }
        DateTime reportDate = this.ReportDate;
        SortedDictionary<DateTime, decimal> cashBalances = new SortedDictionary<DateTime, decimal>();
        for (DateTime date = reportDate.AddYears(-1); date > first.Date; date = date.AddYears(-1))
        {
            cashBalances.Add(date, 0);
        }
        if (cashBalances.Count == 0)
        {
            return;
        }
        await Task.Run(() => this.Money.GetCashBalanceNormalizedBatch(cashBalances, a => a.Type != AccountType.Loan));

        foreach (DateTime date in cashBalances.Keys.Reverse())
        {
            if (this.historicalChart != chart)
            {
                break; // the report was generated again
            }
            decimal cashBalance = cashBalances[date];
            decimal networth = await Task.Run(async () => this.GetNormalizedAmount(cashBalance) + this.GetTotalLoansBalance(date) + await this.CalculatePortfolioBalance(date));
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                ChartDataValue value = new ChartDataValue
                {
                    Label = date.Year.ToString(CultureInfo.CurrentCulture),
                    Value = (double)networth,
                    Color = color,
                    UserData = date,
                    Series = series,
                };
                series.Values.Insert(0, value);
                chart.Refresh();
            });
        }
    }

    /// <summary>The market value of every holding on <paramref name="date"/>, in the report currency.</summary>
    private async Task<decimal> CalculatePortfolioBalance(DateTime date)
    {
        CostBasisCalculator calc = new CostBasisCalculator(this.Money, date);
        decimal total = 0;
        foreach (AccountHoldings accountHolding in calc.GetAccountHoldings())
        {
            foreach (SecurityPurchase holding in accountHolding.GetHoldings())
            {
                decimal price = await this.cache.GetSecurityMarketPrice(date, holding.Security);
                total += holding.FuturesFactor * holding.UnitsRemaining * price;
            }
        }
        return this.GetNormalizedAmount(total);
    }

    private decimal WriteAssetAccountRows(ReportWriter writer, List<ChartValue> data)
    {
        decimal totalBalance = 0;
        foreach (Account a in this.Money.Accounts.GetAccounts(false))
        {
            if (a.Type == AccountType.Asset)
            {
                Account account = a;
                decimal balance = this.Money.GetCashBalanceNormalized(this.ReportDate, x => x == account);
                if (balance != 0)
                {
                    Color color = this.GetRandomColor();
                    data.Add(new ChartValue { Label = a.Name, Value = (double)balance.RoundToNearestCent(), Color = color });
                    this.WriteRow(writer, color, a.Name, balance, null);
                    totalBalance += balance;
                }
            }
        }
        return totalBalance;
    }

    private decimal WriteLoanAccountRows(ReportWriter writer, List<ChartValue> data, bool liabilities)
    {
        decimal totalBalance = 0;
        foreach (Account a in this.Money.Accounts.GetAccounts(false))
        {
            if (a.Type == AccountType.Loan)
            {
                Loan loan = this.Money.GetOrCreateLoanAccount(a);
                if (loan != null && loan.IsLiability == liabilities)
                {
                    decimal balance = loan.ComputeLoanAccountBalance(this.ReportDate);
                    if (balance != 0)
                    {
                        Color color = this.GetRandomColor();
                        data.Add(new ChartValue { Label = a.Name, Value = (double)Math.Abs(balance).RoundToNearestCent(), Color = color });
                        this.WriteRow(writer, color, a.Name, balance, null);
                        totalBalance += balance;
                    }
                }
            }
        }
        return totalBalance;
    }

    private decimal GetTotalLoansBalance(DateTime date)
    {
        decimal balance = 0;
        foreach (Account a in this.Money.Accounts.GetAccounts(false))
        {
            if (a.Type == AccountType.Loan)
            {
                Loan loan = this.Money.GetOrCreateLoanAccount(a);
                if (loan != null)
                {
                    balance += a.GetNormalizedAmount(loan.ComputeLoanAccountBalance(date));
                }
            }
        }
        return this.GetNormalizedAmount(balance);
    }

    private void OnPieSliceClicked(object? sender, ChartValue slice)
    {
        switch (slice.UserData)
        {
            case SecurityGroup group:
                this.OnSecurityGroupSelected(group);
                break;
            case AccountGroup group:
                this.OnSelectCashGroup(group);
                break;
            case Account account:
                this.NavigateTo(account);
                break;
        }
    }

    /// <summary>Shows the holdings of <paramref name="group"/> with a <see cref="PortfolioReport"/> (as the WPF app did), Back returning here.</summary>
    private void OnSecurityGroupSelected(SecurityGroup group)
    {
        PortfolioReport? previous = this.portfolio;
        PortfolioReport portfolio = new PortfolioReport(this.Money, this.cache)
        {
            SelectedGroup = group,
            ReportDate = this.ReportDate,
        };
        // the inner report's links and drill downs go through this one, which the report view listens to
        portfolio.SecuritySelected += (_, security) => this.NavigateTo(security);
        portfolio.Navigate += (_, target) => this.NavigateTo(target);
        portfolio.DrilledDown += (_, undo) => this.DrillDown(undo);
        this.portfolio = portfolio;
        this.DrillDown(() => this.portfolio = previous);
    }

    /// <summary>Shows the cash balances of the accounts in <paramref name="group"/>, Back returning here.</summary>
    private void OnSelectCashGroup(AccountGroup group)
    {
        AccountGroup? previous = this.accountGroup;
        this.accountGroup = group;
        this.DrillDown(() => this.accountGroup = previous);
    }

    /// <summary>
    /// The cash balance of each account of <paramref name="group"/> with a pie chart: the WPF PortfolioReport's account
    /// group mode, which the Avalonia PortfolioReport does not have.
    /// </summary>
    private void WriteCashBalances(ReportWriter writer, AccountGroup group)
    {
        writer.WriteHeading(group.Title + " Cash Balances");
        this.WriteCurrencyHeading(writer, this.DefaultCurrency);
        if (this.ReportDate.Date != DateTime.Today)
        {
            writer.WriteSubHeading("As of " + this.ReportDate.Date.AddDays(-1).ToLongDateString());
        }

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
        writer.WriteColumnDefinition("Auto", 300, double.MaxValue);
        writer.WriteColumnDefinition("Auto", 100, double.MaxValue);
        writer.EndColumnDefinitions();

        WriteHeaderRow(writer, "Account", "Cash Balance");
        List<ChartValue> data = [];
        decimal total = 0;
        foreach (Account account in this.Money.Accounts.GetAccounts())
        {
            if (group.Filter(account))
            {
                Account a = account;
                decimal balance = this.Money.GetCashBalanceNormalized(this.ReportDate, x => x == a);
                if (balance != 0)
                {
                    Color color = this.GetRandomColor();
                    data.Add(new ChartValue { Label = a.Name, Value = (double)balance.RoundToNearestCent(), Color = color, UserData = a });
                    this.WriteRow(writer, color, a.Name, balance, () => this.NavigateTo(a));
                    total += balance;
                }
            }
        }
        WriteHeaderRow(writer, "Total", this.GetFormattedNormalizedAmount(total));
        writer.EndTable();
        writer.EndCell();

        writer.StartCell();
        writer.WriteElement(this.CreatePieChart(data));
        writer.EndCell();
        writer.EndTable();

        this.WriteTrailer(writer, this.ReportDate);
    }

    private static bool IsBankAccount(Account a)
        => a.Type is not (AccountType.Credit // shown as liabilities
            or AccountType.Asset
            or AccountType.Brokerage
            or AccountType.Retirement
            or AccountType.Loan);

    /// <summary>
    /// Writes the market value of the holdings of the accounts <paramref name="filter"/> picks, a row per security type;
    /// returns the total and whether some security has no type.
    /// </summary>
    private async Task<(decimal Total, bool HasNoneType)> WriteSecurities(ReportWriter writer, List<ChartValue> data, TaxStatus status, Predicate<Account> filter)
    {
        bool hasNoneType = false;
        decimal balance = 0;
        Dictionary<SecurityType, decimal> byType = new Dictionary<SecurityType, decimal>();
        Dictionary<SecurityType, SecurityGroup> groupsByType = new Dictionary<SecurityType, SecurityGroup>();
        string prefix = status switch
        {
            TaxStatus.TaxDeferred => "Tax Deferred",
            TaxStatus.TaxFree => "Tax Free",
            _ => string.Empty,
        };

        CostBasisCalculator calc = new CostBasisCalculator(this.Money, this.ReportDate);
        foreach (SecurityGroup securityTypeGroup in calc.GetHoldingsBySecurityType(filter))
        {
            securityTypeGroup.TaxStatus = status; // inherited from the account
            securityTypeGroup.Filter = filter;
            SecurityType type = securityTypeGroup.Type;
            byType.TryGetValue(type, out decimal sb);
            foreach (SecurityPurchase sp in securityTypeGroup.Purchases)
            {
                decimal price = await this.cache.GetSecurityMarketPrice(this.ReportDate, sp.Security);
                sb += sp.FuturesFactor * sp.UnitsRemaining * price;
            }
            byType[type] = sb;
            groupsByType[type] = securityTypeGroup;
        }

        if (byType.Count > 0)
        {
            foreach (SecurityType st in new[]
            {
                SecurityType.Bond,
                SecurityType.MutualFund,
                SecurityType.Equity,
                SecurityType.MoneyMarket,
                SecurityType.ETF,
                SecurityType.Reit,
                SecurityType.Futures,
                SecurityType.Private,
                SecurityType.None,
            })
            {
                if (byType.TryGetValue(st, out decimal sb))
                {
                    Color color = this.GetRandomColor();
                    string caption = Security.GetSecurityTypeCaption(st);
                    string tooltip = string.IsNullOrEmpty(prefix) ? caption : prefix + " " + caption;
                    SecurityGroup group = groupsByType[st];
                    data.Add(new ChartValue { Label = tooltip, Value = (double)Math.Abs(sb).RoundToNearestCent(), Color = color, UserData = group });
                    if (st == SecurityType.None)
                    {
                        hasNoneType = true;
                        caption += "*";
                    }
                    this.WriteRow(writer, color, caption, sb, () => this.OnSecurityGroupSelected(group));
                    balance += sb;
                }
            }
        }
        else
        {
            this.WriteRow(writer, this.GetRandomColor(), "N/A", 0, null);
        }
        return (balance, hasNoneType);
    }

    private static void WriteHeader(ReportWriter writer, string caption)
    {
        writer.StartHeaderRow();
        writer.StartCell(1, 3);
        writer.WriteParagraph(caption);
        writer.EndCell();
        writer.EndHeaderRow();
    }

    private static void WriteHeaderRow(ReportWriter writer, string caption, string amount)
    {
        writer.StartHeaderRow();
        writer.StartCell(1, 2);
        writer.WriteParagraph(caption);
        writer.EndCell();
        writer.StartCell();
        writer.WriteNumber(amount);
        writer.EndCell();
        writer.EndHeaderRow();
    }

    private void WriteRow(ReportWriter writer, Color color, string name, decimal balance, Action? hyperlink)
    {
        writer.StartRow();
        writer.StartCell();
        writer.WriteElement(new Rectangle { Width = 20, Height = 16, Fill = new SolidColorBrush(color) });
        writer.EndCell();
        writer.StartCell();
        if (hyperlink != null)
        {
            writer.WriteHyperlink(name, FontStyle.Normal, FontWeight.Normal, hyperlink);
        }
        else
        {
            writer.WriteParagraph(name);
        }
        writer.EndCell();
        writer.StartCell();
        writer.WriteNumber(this.GetFormattedNormalizedAmount(balance));
        writer.EndCell();
        writer.EndRow();
    }

    private Color GetRandomColor()
        => Color.FromRgb((byte)this.rand.Next(this.minRandColor, this.maxRandColor),
            (byte)this.rand.Next(this.minRandColor, this.maxRandColor),
            (byte)this.rand.Next(this.minRandColor, this.maxRandColor));

    // ---------------------------------------------------------------- remembered options (the file WPF uses)

    /// <summary>Shares <c>Reports/NetworthReportState.xml</c> with WPF. As in WPF, only the currency is restored, not the date.</summary>
    public class NetworthReportState
    {
        public DateTime ReportDate { get; set; }

        public string? NormalizedCurrency { get; set; }
    }

    /// <inheritdoc />
    protected override object? GetState() => new NetworthReportState { ReportDate = this.ReportDate, NormalizedCurrency = this.NormalizedCurrency };

    /// <inheritdoc />
    protected override void ApplyState(object state)
    {
        if (state is NetworthReportState saved)
        {
            this.NormalizedCurrency = saved.NormalizedCurrency;
        }
    }

}
