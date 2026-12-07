using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Walkabout.Data;
using Walkabout.StockQuotes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// The balance (cash plus investment value) of every account with a non-zero balance as of the report date, grouped by
/// account type, with a grand total when all accounts share a currency. Ported from the WPF AccountSummaryReport; the
/// account names link to their transactions and the options pick a currency to normalize to.
/// </summary>
public sealed class AccountSummaryReport : Report
{
    private readonly StockQuoteCache? cache;
    private string? commonSymbol;

    /// <summary>Creates the report over <paramref name="money"/>; <paramref name="cache"/> prices past holdings.</summary>
    public AccountSummaryReport(MoneyData money, StockQuoteCache? cache)
        : base(money)
    {
        this.cache = cache;
        this.ReportDate = DateTime.Today;
    }

    /// <inheritdoc />
    public override bool HasReportDate => true;

    /// <summary>The symbol of the currency to report in, or empty for the default currency.</summary>
    public string? NormalizeCurrency { get; set; }

    /// <inheritdoc />
    public override Control? CreateOptions()
    {
        // same choices as the WPF reports panel: blank (the default currency) then every currency code
        List<string> codes = [string.Empty];
        foreach (CurrencyCode code in Enum.GetValues<CurrencyCode>())
        {
            codes.Add(code.ToString());
        }
        ComboBox picker = new ComboBox
        {
            Name = "NormalizeCurrencyPicker",
            ItemsSource = codes,
            SelectedItem = this.NormalizeCurrency ?? string.Empty,
            MinWidth = 90,
            VerticalAlignment = VerticalAlignment.Center,
        };
        picker.SelectionChanged += (_, _) =>
        {
            string selected = picker.SelectedItem as string ?? string.Empty;
            if (selected != (this.NormalizeCurrency ?? string.Empty))
            {
                this.NormalizeCurrency = selected;
                this.Regenerate();
            }
        };
        StackPanel panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = "Normalize currency:", VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(picker);
        return panel;
    }

    /// <inheritdoc />
    public override async Task Generate(ReportWriter writer)
    {
        if (this.ReportDate == DateTime.MinValue)
        {
            this.ReportDate = DateTime.Now;
        }

        this.commonSymbol = null;
        CostBasisCalculator calc = new CostBasisCalculator(this.Money, this.ReportDate);
        writer.WriteHeading("Account Summary as of " + this.ReportDate.ToString("D"));

        this.SetDefaultCurrency(writer, this.NormalizeCurrency);
        Currency? currency = this.DefaultCurrency;

        writer.StartTable();
        writer.StartColumnDefinitions();
        writer.WriteColumnDefinition("400", 400, 400);
        writer.WriteColumnDefinition("100", 100, 100);
        writer.WriteColumnDefinition("100", 100, 100);
        writer.EndColumnDefinitions();

        decimal total = 0;
        foreach (AccountType type in Enum.GetValues<AccountType>())
        {
            if (type != AccountType.CategoryFund)
            {
                total += await this.WriteAccountSummary(writer, calc, currency, type);
            }
        }
        if (total != 0 && !string.IsNullOrEmpty(this.commonSymbol))
        {
            WriteHeader(writer, "Total");
            WriteRow(writer, "All Accounts", total, this.commonSymbol, null);
        }
        writer.EndTable();

        this.WriteTrailer(writer, this.ReportDate);
    }

    /// <summary>Uses the currency named <paramref name="normalizedCurrency"/>, or the default one when it is empty.</summary>
    private void SetDefaultCurrency(ReportWriter writer, string? normalizedCurrency)
    {
        if (!string.IsNullOrEmpty(normalizedCurrency))
        {
            Currency? currency = this.Money.Currencies.FindCurrency(normalizedCurrency);
            if (currency == null)
            {
                writer.WriteParagraph(string.Format("Currency {0} not found, please add it using View/Currencies", normalizedCurrency),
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

    private static void WriteHeader(ReportWriter writer, string caption)
    {
        writer.StartHeaderRow();
        writer.StartCell(1, 3);
        writer.WriteParagraph(caption);
        writer.EndCell();
        writer.EndHeaderRow();
    }

    /// <summary>Writes the accounts of <paramref name="type"/>; returns their total, or 0 when their currencies differ.</summary>
    private async Task<decimal> WriteAccountSummary(ReportWriter writer, CostBasisCalculator calc, Currency? currency, AccountType type)
    {
        List<Account> accounts = this.Money.Accounts.GetAccountsByType(type, false);
        decimal normalizedTotal = 0;
        bool various = false;
        bool heading = true;
        bool normalize = currency != null;

        foreach (Account account in accounts)
        {
            Transactions transactions = this.Money.Transactions;
            IList<Transaction> rows = transactions.GetTransactionsFrom(account);
            AccountBalanceInfo balance = await transactions.GetBalance(calc, this.cache, rows, account, normalize, false);
            decimal amount = balance.Balance + balance.InvestmentValue;

            string symbol;
            if (currency != null && currency.Ratio != 0)
            {
                symbol = currency.Symbol;
                amount = account.GetNormalizedAmount(amount) / currency.Ratio;
            }
            else
            {
                symbol = account.GetCurrency().Symbol;
            }

            normalizedTotal += amount;
            if (this.commonSymbol == null)
            {
                this.commonSymbol = symbol;
            }
            else if (this.commonSymbol != symbol)
            {
                various = true;
            }

            if (amount != 0)
            {
                if (heading)
                {
                    WriteHeader(writer, type.ToString() + " Accounts");
                    heading = false;
                }
                WriteRow(writer, account.Name, amount, symbol, () => this.NavigateTo(account));
            }
        }
        if (!heading)
        {
            // an empty header row makes a gap between the types
            WriteHeader(writer, string.Empty);
        }
        return various ? 0 : normalizedTotal;
    }

    private static void WriteRow(ReportWriter writer, string name, decimal balance, string currency, Action? hyperlink)
    {
        writer.StartRow();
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
        writer.WriteNumber(balance.ToString("C2"));
        writer.EndCell();

        writer.StartCell();
        // the symbol is smaller than the amounts, as in WPF (WriteParagraph has no font size)
        writer.WriteElement(new SelectableTextBlock { Text = currency, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        writer.EndCell();
        writer.EndRow();
    }

    // ---------------------------------------------------------------- remembered options (the file WPF uses)

    /// <summary>Shares <c>Reports/AccountSummaryReportState.xml</c> with WPF. As in WPF, only the currency is restored, not the date.</summary>
    public class AccountSummaryReportState
    {
        public DateTime ReportDate { get; set; }

        public string? NormalizeCurrency { get; set; }
    }

    /// <inheritdoc />
    protected override object? GetState() => new AccountSummaryReportState { ReportDate = this.ReportDate, NormalizeCurrency = this.NormalizeCurrency };

    /// <inheritdoc />
    protected override void ApplyState(object state)
    {
        if (state is AccountSummaryReportState saved)
        {
            this.NormalizeCurrency = saved.NormalizeCurrency;
        }
    }

}
