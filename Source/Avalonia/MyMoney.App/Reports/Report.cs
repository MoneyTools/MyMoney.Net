using System;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Media;
using Walkabout.Data;
using Walkabout.Utilities;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// A report that writes itself with a <see cref="ReportWriter"/>: the Avalonia counterpart of the WPF app's Report base
/// class (report date, currency normalization, trailer).
/// </summary>
public abstract class Report
{
    private Currency? currency;
    private CultureInfo? currencyCulture;

    protected Report(MoneyData money)
    {
        this.Money = money;
        this.ReportDate = DateTime.Now;
    }

    public MoneyData Money { get; }

    /// <summary>The date the report is as of.</summary>
    public DateTime ReportDate { get; set; }

    /// <summary>Whether the report offers a date to pick.</summary>
    public virtual bool HasReportDate => false;

    /// <summary>Raised when the report wants to be generated again (after a drill down, say).</summary>
    public event EventHandler? RegenerateRequested;

    public abstract Task Generate(ReportWriter writer);

    /// <summary>
    /// Raised when the report asks to show something else: an <see cref="Walkabout.Data.Account"/>, <see cref="Category"/>,
    /// <see cref="Payee"/>, <see cref="Security"/>, a <see cref="Transaction"/> (in its account), or a
    /// <see cref="TransactionList"/>.
    /// </summary>
    public event EventHandler<object>? Navigate;

    /// <summary>Asks the app to show <paramref name="target"/> (see <see cref="Navigate"/>).</summary>
    protected void NavigateTo(object target) => this.Navigate?.Invoke(this, target);

    /// <summary>
    /// The report's own options (an interval, a year, a currency...) for the report toolbar, or null. Called each time
    /// the report is shown; an option that changes the report calls <see cref="Regenerate"/>.
    /// </summary>
    public virtual Avalonia.Controls.Control? CreateOptions() => null;

    /// <summary>Raised when the report drills down, with the action that undoes it (for a Back button).</summary>
    public event EventHandler<Action>? DrilledDown;

    protected void Regenerate() => this.RegenerateRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Reports a drill down that <paramref name="undo"/> reverts, then generates the report again.</summary>
    protected void DrillDown(Action undo)
    {
        this.DrilledDown?.Invoke(this, undo);
        this.Regenerate();
    }

    public Currency? DefaultCurrency
    {
        get => this.currency ?? this.Money.Currencies.DefaultCurrency;
        set
        {
            this.currency = value ?? this.Money.Currencies.DefaultCurrency;
            if (this.currency != null)
            {
                this.currencyCulture = Currency.GetCultureForCurrency(this.currency.Symbol);
            }
        }
    }

    public CultureInfo? CurrencyCulture => this.currencyCulture;

    public decimal GetNormalizedAmount(decimal amount)
    {
        if (this.currency != null)
        {
            decimal ratio = this.currency.Ratio == 0 ? 1 : this.currency.Ratio;
            amount /= ratio;
        }
        return amount;
    }

    public string GetFormattedNormalizedAmount(decimal amount, int decimalPlace = 2)
        => StringHelpers.GetFormattedAmount(this.GetNormalizedAmount(amount), this.currencyCulture, decimalPlace);

    public void WriteCurrencyHeading(ReportWriter writer, Currency? currency)
    {
        if (currency != null)
        {
            writer.WriteHeading("Currency " + currency.Symbol);
        }
    }

    protected void WriteTrailer(ReportWriter writer, DateTime reportDate)
    {
        if (this.DefaultCurrency != null && this.DefaultCurrency.Ratio != 1 && this.CurrencyCulture != null)
        {
            string amount = string.Format(this.CurrencyCulture, "{0:C}", 1 / this.DefaultCurrency.Ratio);
            RegionInfo region = new RegionInfo(this.CurrencyCulture.Name);
            writer.WriteParagraph("Conversion $1 USD is " + amount + " in " + region.CurrencyEnglishName, FontStyle.Italic, FontWeight.Normal, ReportWriter.GrayBrush);
        }
        writer.WriteParagraph("Generated for " + reportDate.ToLongDateString(), FontStyle.Italic, FontWeight.Normal, ReportWriter.GrayBrush);
    }
}

/// <summary>Transactions a report links to (the ones behind a total, say), with a caption for the view.</summary>
public sealed record TransactionList(string Caption, System.Collections.Generic.IList<Transaction> Transactions);
