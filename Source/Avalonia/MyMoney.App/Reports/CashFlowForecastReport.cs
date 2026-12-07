using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MyMoney.App.Charts;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Utilities;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// The balance of the bank (checking and savings) accounts forecast for the next month or year, ported from the WPF
/// CashFlowForecastReport: starting from the balances on the report date, every recurring payment and income found in
/// the last 5 years is predicted forward, and the running balance is drawn as an area chart (one point per predicted
/// payment, its tooltip showing the date, balance and amount).
/// </summary>
public sealed class CashFlowForecastReport : Report
{
    /// <summary>The interval option that forecasts a year.</summary>
    public const string ByYears = "By Years";

    /// <summary>The interval option that forecasts a month.</summary>
    public const string ByMonth = "By Month";

    private readonly StockQuoteCache cache;

    /// <summary>Creates the report as of today, forecasting one month, in the default currency.</summary>
    public CashFlowForecastReport(MoneyData money, StockQuoteCache cache)
        : base(money)
    {
        this.cache = cache;
        this.ReportDate = DateTime.Today;
    }

    /// <inheritdoc />
    public override bool HasReportDate => true;

    /// <summary>Whether a year is forecast (else a month).</summary>
    public bool ByYear { get; set; }

    /// <summary>The currency code amounts are shown in, or null or empty for the default currency.</summary>
    public string? NormalizedCurrency { get; set; }

    /// <summary>The bank balance on the report date, in the report currency (0 until generated).</summary>
    public decimal StartingBalance { get; private set; }

    /// <summary>The forecast balance at the end of the interval, in the report currency (0 until generated).</summary>
    public decimal EndingBalance { get; private set; }

    /// <summary>The chart of the last generation, or null when there was nothing to forecast.</summary>
    public AreaChart? Chart { get; private set; }

    /// <summary>The interval and currency (the WPF report panel's rows for this report).</summary>
    public override Control? CreateOptions()
    {
        ComboBox interval = new ComboBox { Name = "ForecastInterval", ItemsSource = new[] { ByYears, ByMonth }, SelectedIndex = this.ByYear ? 0 : 1 };
        interval.SelectionChanged += (_, _) =>
        {
            bool byYear = (string?)interval.SelectedItem == ByYears;
            if (byYear != this.ByYear)
            {
                this.ByYear = byYear;
                this.Regenerate();
            }
        };

        List<string> currencies = [string.Empty];
        currencies.AddRange(Enum.GetNames<CurrencyCode>());
        ComboBox currency = new ComboBox
        {
            Name = "ForecastCurrency",
            ItemsSource = currencies,
            SelectedItem = this.NormalizedCurrency ?? string.Empty,
            MaxDropDownHeight = 400,
        };
        currency.SelectionChanged += (_, _) =>
        {
            string selected = (string?)currency.SelectedItem ?? string.Empty;
            if (selected != (this.NormalizedCurrency ?? string.Empty))
            {
                this.NormalizedCurrency = selected;
                this.Regenerate();
            }
        };

        StackPanel panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(Label("Interval"));
        panel.Children.Add(interval);
        panel.Children.Add(Label("Currency"));
        panel.Children.Add(currency);
        return panel;
    }

    /// <summary>
    /// The transactions of the last <paramref name="years"/> years up to the report date that can be recurring
    /// payments (not deleted, void or transfers, and with a payee), most recent first.
    /// </summary>
    public IList<Transaction> GetRecent(int years = 5)
    {
        DateTime today = this.ReportDate;
        DateTime start = today.AddYears(-years);
        List<Transaction> view = [];
        foreach (Transaction t in this.Money.Transactions.GetAllTransactions())
        {
            if (t.IsDeleted || t.Status == TransactionStatus.Void || t.Account == null ||
                t.Date < start || t.Date > today || t.Payee == null || t.Transfer != null)
            {
                continue;
            }
            view.Add(t);
        }

        view.Sort(new TransactionComparerByDateDescending());
        return view;
    }

    /// <inheritdoc />
    public override async Task Generate(ReportWriter writer)
    {
        this.Chart = null;
        this.StartingBalance = 0;
        this.EndingBalance = 0;
        this.SetDefaultCurrency(writer);

        ChartDataSeries series = new ChartDataSeries("Cash Flow")
        {
            Category = new ChartCategory("Forecast", Color.FromRgb(0x36, 0x79, 0x41)),
        };
        IList<Transaction> recent = this.GetRecent();
        DateTime reportDate = this.ReportDate;

        writer.WriteHeading("Cash Flow Forecast Report for " + reportDate.ToString("D"));
        this.WriteCurrencyHeading(writer, this.DefaultCurrency);

        CostBasisCalculator calc = new CostBasisCalculator(this.Money, reportDate);
        // the WPF report leaves account balances in their own currency (its "todo: currency != null")
        bool normalize = false;
        int accountsFound = 0;
        decimal startingBalance = 0;
        foreach (Account account in this.Money.Accounts.AllAccounts)
        {
            if (account.IsDeleted || !(account.Type == AccountType.Checking || account.Type == AccountType.Savings))
            {
                continue;
            }
            accountsFound++;
            Transactions transactions = this.Money.Transactions;
            IList<Transaction> rows = transactions.GetTransactionsFrom(account, t => t.Date < reportDate);
            AccountBalanceInfo balance = await transactions.GetBalance(calc, this.cache, rows, account, normalize, true);
            startingBalance += this.GetNormalizedAmount(balance.Balance + balance.InvestmentValue);
        }

        if (accountsFound == 0)
        {
            writer.WriteParagraph("No bank accounts found, so no cash flow forecast can be generated.");
            writer.WriteParagraph("Please set the account type on your accounts.");
            this.WriteTrailer(writer, reportDate);
            return;
        }

        IDictionary<string, Payments> outgoing = Payments.FindRecurringPayments(recent, reportDate);
        IDictionary<string, Payments> incoming = Payments.FindRecurringIncomes(recent, reportDate);
        if (outgoing.Count == 0 && incoming.Count == 0)
        {
            writer.WriteParagraph("No recurring incomes found in the last 5 years.");
            writer.WriteParagraph("Please ensure you have added categories of type Income to some of your transactions.");
            this.WriteTrailer(writer, reportDate);
            return;
        }

        DateTime start = this.ReportDate;
        DateTime end = this.ByYear ? start.AddYears(1) : start.AddMonths(1);
        List<ChartDataValue> sorted = [];
        foreach (Payments p in outgoing.Values)
        {
            this.AddPredictions(sorted, p, end);
        }
        foreach (Payments p in incoming.Values)
        {
            this.AddPredictions(sorted, p, end);
        }

        // a stable sort, as List.Sort is not: payments on the same day keep the order they were found in
        List<ChartDataValue> byDate = [.. sorted.OrderBy(v => v.Date!.Value)];

        decimal cumulative = startingBalance;
        writer.WriteParagraph("Starting balance " + this.FormatAmount(startingBalance));
        series.Add(new ChartDataValue("Starting Balance", (double)cumulative, new ChartUserData(start, 0)) { Date = start });
        foreach (ChartDataValue v in byDate)
        {
            cumulative += ((ChartUserData)v.UserData!).PaymentAmount;
            v.Value = (double)cumulative;
            series.Add(v);
        }
        writer.WriteParagraph("Ending balance " + this.FormatAmount(cumulative));
        this.StartingBalance = startingBalance;
        this.EndingBalance = cumulative;

        ChartData data = new ChartData { Title = "Cash Flow Forecast" };
        data.AddSeries(series);
        this.Chart = new AreaChart
        {
            Name = "CashFlowForecastChart",
            Width = 1024,
            Height = 600,
            HorizontalAlignment = HorizontalAlignment.Left,
            Data = data,
            AxisFormat = "C0",
            ToolTipGenerator = this.OnGenerateTip,
        };
        writer.WriteElement(this.Chart);

        this.WriteTrailer(writer, reportDate);
    }

    /// <summary>Adds a value for each payment <paramref name="p"/> predicts before <paramref name="end"/>.</summary>
    private void AddPredictions(List<ChartDataValue> values, Payments p, DateTime end)
    {
        while (p.NextDate < end)
        {
            DateTime d = p.NextDate;
            // GetNextPrediction advances NextDate, ending the loop
            decimal a = this.GetNormalizedAmount((decimal)p.GetNextPrediction());
            values.Add(new ChartDataValue(p.Category, (double)a, new ChartUserData(d, a)) { Date = d });
        }
    }

    private object OnGenerateTip(ChartDataValue value)
    {
        ChartUserData u = (ChartUserData)value.UserData!;
        StackPanel tip = new StackPanel { Orientation = Orientation.Vertical };
        tip.Children.Add(new TextBlock { Text = value.Label, FontWeight = FontWeight.Bold });
        tip.Children.Add(new TextBlock { Text = "Date " + u.Date.ToString("D") });
        tip.Children.Add(new TextBlock { Text = "Balance " + this.FormatAmount((decimal)value.Value) });
        if (u.PaymentAmount != 0)
        {
            tip.Children.Add(new TextBlock { Text = "Amount " + this.FormatAmount(u.PaymentAmount) });
        }
        return tip;
    }

    /// <summary>
    /// Formats an amount already in the report currency (the WPF report normalized these a second time, which only
    /// mattered with a currency other than the default).
    /// </summary>
    private string FormatAmount(decimal amount) => StringHelpers.GetFormattedAmount(amount, this.CurrencyCulture, 2);

    private static TextBlock Label(string text) => new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };

    private void SetDefaultCurrency(ReportWriter writer)
    {
        if (!string.IsNullOrEmpty(this.NormalizedCurrency))
        {
            Currency? currency = this.Money.Currencies.FindCurrency(this.NormalizedCurrency);
            if (currency == null)
            {
                writer.WriteParagraph(string.Format("Currency {0} not found, please add it using View/Currencies", this.NormalizedCurrency),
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

    /// <summary>What a chart point is: its date and the payment that moved the balance there (0 for the start).</summary>
    public sealed record ChartUserData(DateTime Date, decimal PaymentAmount);
}
