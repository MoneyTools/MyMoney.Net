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

    // ---------------------------------------------------------------- remembered options

    /// <summary>
    /// The folder the report's options are kept in (Reports next to the database, as WPF), or null to keep none.
    /// Set by <see cref="LoadState"/>.
    /// </summary>
    public string? StateFolder { get; set; }

    /// <summary>
    /// The options to remember, as an XML-serializable object named like WPF's state class (the file is
    /// <c>&lt;type name&gt;.xml</c>, so both apps share it), or null when there is nothing to remember.
    /// </summary>
    protected virtual object? GetState() => null;

    /// <summary>Applies options read back from disk (only those WPF applies from disk: not the report date).</summary>
    protected virtual void ApplyState(object state)
    {
    }

    /// <summary>Reads the report's options from <paramref name="folder"/>, if it has any saved there; remembers the folder.</summary>
    public void LoadState(string? folder)
    {
        this.StateFolder = folder;
        if (string.IsNullOrEmpty(folder) || this.GetState() is not object current)
        {
            return;
        }
        try
        {
            string path = System.IO.Path.Combine(folder, current.GetType().Name + ".xml");
            if (System.IO.File.Exists(path))
            {
                using System.IO.FileStream stream = System.IO.File.OpenRead(path);
                if (new System.Xml.Serialization.XmlSerializer(current.GetType()).Deserialize(stream) is object saved)
                {
                    this.ApplyState(saved);
                }
            }
        }
        catch (Exception)
        {
            // as WPF: a file that can't be read means the defaults
        }
    }

    /// <summary>Writes the report's options to <see cref="StateFolder"/> (each time it is generated, as WPF).</summary>
    public void SaveState()
    {
        if (string.IsNullOrEmpty(this.StateFolder) || this.GetState() is not object state)
        {
            return;
        }
        try
        {
            System.IO.Directory.CreateDirectory(this.StateFolder);
            using System.IO.FileStream stream = System.IO.File.Create(System.IO.Path.Combine(this.StateFolder, state.GetType().Name + ".xml"));
            new System.Xml.Serialization.XmlSerializer(state.GetType()).Serialize(stream, state);
        }
        catch (Exception)
        {
            // as WPF: not remembering the options is not worth an error
        }
    }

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
