using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Walkabout.Data;
using Walkabout.Taxes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Reports;

/// <summary>
/// The income tax report for a (fiscal) year: sales tax, the totals of the categories linked to tax categories, then
/// the short and long term capital gains of security sales. Ported from the WPF TaxReport; the .txf export is not
/// ported yet.
/// </summary>
public sealed class TaxReport : Report
{
    /// <summary>The report type that includes every account.</summary>
    public const string ReportTypeAllAccounts = "All Accounts";

    /// <summary>The report type that only includes investment transactions.</summary>
    public const string ReportTypeInvestmentsOnly = "Investments Only";

    /// <summary>Consolidates sales of a security on the same date acquired.</summary>
    public const string ConsolidationDateAcquired = "Date Acquired";

    /// <summary>Consolidates sales of a security on the same date sold (date acquired reported as VARIOUS).</summary>
    public const string ConsolidationDateSold = "Date Sold";

    private const string FiscalPrefix = "FY ";

    /// <summary>Creates the report for the current tax year.</summary>
    /// <param name="money">The data.</param>
    /// <param name="fiscalYearStart">The month the fiscal year starts (0 for January), from the database settings.</param>
    public TaxReport(MoneyData money, int fiscalYearStart = 0)
        : base(money)
    {
        this.FiscalYearStart = fiscalYearStart;
        this.SetYear(DateTime.Now.Year);
    }

    /// <summary>The month the fiscal year starts: 0 for January, 6 for July...</summary>
    public int FiscalYearStart { get; }

    /// <summary>The first day of the reported year.</summary>
    public DateTime StartDate { get; private set; }

    /// <summary>The day after the reported year.</summary>
    public DateTime EndDate { get; private set; }

    /// <summary>Whether only investment transactions are summarized in the tax categories.</summary>
    public bool InvestmentsOnly { get; set; }

    /// <summary>Whether capital gains are consolidated on the date sold rather than the date acquired.</summary>
    public bool ConsolidateOnDateSold { get; set; }

    /// <summary>
    /// Reports on <paramref name="year"/>: a calendar year, or for a fiscal year the year it ends in ("FY 2020" is
    /// July 2019 to July 2020). A year that has not started yet falls back to the one before.
    /// </summary>
    public void SetYear(int year)
    {
        (this.StartDate, this.EndDate) = GetYearRange(year, this.FiscalYearStart);
    }

    /// <inheritdoc />
    public override Control? CreateOptions()
    {
        var (firstYear, lastYear) = this.Money.Transactions.GetTaxYearRange(this.FiscalYearStart);
        ComboBox years = CreateYearPicker(firstYear, lastYear, this.FiscalYearStart, this.StartDate, this.EndDate);
        years.SelectionChanged += (_, _) =>
        {
            if (years.SelectedItem is string label && ParseYear(label) is int year)
            {
                this.SetYear(year);
                this.Regenerate();
            }
        };

        ComboBox consolidation = new ComboBox
        {
            Name = "ConsolidationPicker",
            ItemsSource = new[] { ConsolidationDateAcquired, ConsolidationDateSold },
            SelectedIndex = this.ConsolidateOnDateSold ? 1 : 0,
        };
        ToolTip.SetTip(consolidation, "Select how you would like consolidation to be applied");
        consolidation.SelectionChanged += (_, _) =>
        {
            this.ConsolidateOnDateSold = (consolidation.SelectedItem as string) == ConsolidationDateSold;
            this.Regenerate();
        };

        ComboBox reportType = new ComboBox
        {
            Name = "ReportTypePicker",
            ItemsSource = new[] { ReportTypeAllAccounts, ReportTypeInvestmentsOnly },
            SelectedIndex = this.InvestmentsOnly ? 1 : 0,
        };
        ToolTip.SetTip(reportType, "Select the type of report");
        reportType.SelectionChanged += (_, _) =>
        {
            this.InvestmentsOnly = (reportType.SelectedItem as string) == ReportTypeInvestmentsOnly;
            this.Regenerate();
        };

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                Label("Fiscal year:"), years,
                Label("Consolidate securities by:"), consolidation,
                Label("Report Type:"), reportType,
                this.CreateExportTxfButton(),
            },
        };
    }

    /// <summary>Writes the year's tax information as a TurboTax .txf file, as WPF's Export button does.</summary>
    public void ExportTxf(string path)
        => new Walkabout.Importers.TxfExporter(this.Money).Export(path, this.StartDate, this.EndDate, this.InvestmentsOnly, this.ConsolidateOnDateSold);

    private Button CreateExportTxfButton()
    {
        Button button = new Button { Name = "ExportTxfButton", Content = "Export TXF…" };
        ToolTip.SetTip(button, "Export .txf file format for TurboTax");
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(button)?.StorageProvider is not IStorageProvider storage)
            {
                return;
            }
            IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export TXF",
                SuggestedFileName = $"Taxes{this.StartDate.Year}.txf",
                DefaultExtension = "txf",
                FileTypeChoices = [new FilePickerFileType("TXF file") { Patterns = ["*.txf"] }],
            });
            if (file?.TryGetLocalPath() is string path)
            {
                try
                {
                    this.ExportTxf(path);
                }
                catch (Exception ex)
                {
                    Walkabout.Utilities.MessageBoxEx.Show(ex.Message, "Error Exporting .txf", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                }
            }
        };
        return button;
    }

    /// <inheritdoc />
    public override Task Generate(ReportWriter writer)
    {
        writer.WriteHeading("Tax Report For Financial Year " + this.StartDate.Year);
        this.WriteCurrencyHeading(writer, this.DefaultCurrency);

        // find all tax related categories and summarize accordingly.
        this.GenerateCategories(writer);
        this.GenerateCapitalGains(writer);

        this.WriteTrailer(writer, this.ReportDate);
        return Task.CompletedTask;
    }

    /// <summary>The start and end of the tax year <paramref name="year"/> (see <see cref="SetYear"/>).</summary>
    internal static (DateTime Start, DateTime End) GetYearRange(int year, int fiscalYearStart)
    {
        DateTime start = new DateTime(year, fiscalYearStart + 1, 1);
        if (fiscalYearStart > 0)
        {
            // "FY2020" means July 2019 to July 2020: the end date names the year.
            start = start.AddYears(-1);
        }
        if (start > DateTime.Today)
        {
            start = start.AddYears(-1);
        }
        return (start, start.AddYears(1));
    }

    /// <summary>
    /// The year picker of the WPF report panel: the tax years with transactions, latest first ("FY 2020" for fiscal
    /// years), with the reported one selected.
    /// </summary>
    internal static ComboBox CreateYearPicker(int firstYear, int lastYear, int fiscalYearStart, DateTime startDate, DateTime endDate)
    {
        List<string> items = [];
        int selected = -1;
        for (int i = lastYear; i >= firstYear; i--)
        {
            if ((fiscalYearStart > 0 && i == endDate.Year) || (fiscalYearStart == 0 && i == startDate.Year))
            {
                selected = items.Count;
            }
            items.Add(fiscalYearStart > 0 ? FiscalPrefix + i : i.ToString());
        }
        ComboBox box = new ComboBox { Name = "FiscalYearPicker", ItemsSource = items, SelectedIndex = selected };
        ToolTip.SetTip(box, "Enter the financial year for the report");
        return box;
    }

    /// <summary>The year in a year picker label ("2020" or "FY 2020").</summary>
    internal static int? ParseYear(string label)
    {
        if (label.StartsWith(FiscalPrefix, StringComparison.Ordinal))
        {
            label = label.Substring(FiscalPrefix.Length);
        }
        return int.TryParse(label, out int year) ? year : null;
    }

    /// <summary>A caption for an option.</summary>
    internal static TextBlock Label(string text) => new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };

    private bool InRange(DateTime date) => date >= this.StartDate && date < this.EndDate;

    private decimal GetSalesTax()
    {
        decimal total = 0;
        foreach (Transaction t in this.Money.Transactions)
        {
            if (this.InRange(t.Date) && !t.IsDeleted && t.Status != TransactionStatus.Void)
            {
                total += t.NetSalesTax;
            }
        }
        return total;
    }

    private static void WriteHeaders(ReportWriter writer)
    {
        writer.StartTable();
        writer.StartColumnDefinitions();
        for (int i = 0; i < 9; i++)
        {
            writer.WriteColumnDefinition("Auto", 100, double.MaxValue);
        }
        writer.EndColumnDefinitions();

        writer.StartHeaderRow();
        writer.StartCell();
        writer.WriteParagraph("Security");
        writer.EndCell();
        foreach (string header in new[] { "Quantity", "Date Acquired", "Acquisition Price", "Cost Basis", "Date Sold", "Sale Price", "Proceeds", "Gain or Loss" })
        {
            writer.StartCell();
            writer.WriteNumber(header);
            writer.EndCell();
        }
        writer.EndHeaderRow();
    }

    private void GenerateCapitalGains(ReportWriter writer)
    {
        CapitalGainsTaxCalculator calculator = new CapitalGainsTaxCalculator(this.Money, this.EndDate, this.ConsolidateOnDateSold, true);

        List<SecuritySale> errors = calculator.GetSales().Where(s => s.Error != null).ToList();
        if (errors.Count > 0)
        {
            writer.WriteHeading("Errors Found");
            foreach (SecuritySale error in errors)
            {
                writer.WriteParagraph(error.Error);
            }
        }

        if (calculator.Unknown.Any(u => this.InRange(u.DateSold)))
        {
            writer.WriteHeading("Capital Gains with Unknown Cost Basis");

            writer.StartTable();
            writer.StartColumnDefinitions();
            // the WPF report declared 4 columns for these 5 cells; a grid needs all 5
            for (int i = 0; i < 5; i++)
            {
                writer.WriteColumnDefinition("Auto", 100, double.MaxValue);
            }
            writer.EndColumnDefinitions();

            writer.StartHeaderRow();
            writer.StartCell();
            writer.WriteParagraph("Security");
            writer.EndCell();
            foreach (string header in new[] { "Quantity", "Date Sold", "Sale Price", "Proceeds" })
            {
                writer.StartCell();
                writer.WriteNumber(header);
                writer.EndCell();
            }
            writer.EndHeaderRow();

            foreach (SecuritySale data in calculator.Unknown)
            {
                if (!this.InRange(data.DateSold))
                {
                    continue;
                }

                writer.StartRow();
                writer.StartCell();
                writer.WriteParagraph(data.Security.Name);
                writer.EndCell();
                this.WriteNumberCell(writer, Rounded(data.UnitsSold, 3));
                this.WriteNumberCell(writer, data.DateSold.ToShortDateString());
                this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(data.SalePricePerUnit));
                this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(data.SaleProceeds));
                writer.EndRow();
            }

            writer.EndTable();
        }

        this.WriteCapitalGainsSection(writer, "Short Term Capital Gains and Losses", calculator.ShortTerm);
        this.WriteCapitalGainsSection(writer, "Long Term Capital Gains and Losses", calculator.LongTerm);
    }

    private void WriteCapitalGainsSection(ReportWriter writer, string heading, List<SecuritySale> sales)
    {
        // like the WPF report, the section shows when there are sales in any year, with this year's total
        if (sales.Count == 0)
        {
            return;
        }
        decimal total = 0;
        writer.WriteHeading(heading);
        WriteHeaders(writer);
        foreach (SecuritySale data in sales)
        {
            if (!this.InRange(data.DateSold) || data.Account.IsTaxDeferred || data.Account.IsTaxFree)
            {
                continue;
            }
            this.WriteCapitalGains(writer, data);
            total += data.TotalGain;
        }
        this.WriteCapitalGainsTotal(writer, total);
        writer.EndTable();
    }

    private void WriteCapitalGainsTotal(ReportWriter writer, decimal total)
    {
        writer.StartHeaderRow();
        writer.StartCell();
        writer.WriteParagraph("Total");
        writer.EndCell();
        for (int i = 0; i < 7; i++)
        {
            writer.StartCell();
            writer.EndCell();
        }
        this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(GiveUpTheFractionalPennies(total)));
        writer.EndHeaderRow();
    }

    private void WriteCapitalGains(ReportWriter writer, SecuritySale data)
    {
        writer.StartRow();
        writer.StartCell();
        writer.WriteParagraph(data.Security.Name);
        writer.EndCell();
        this.WriteNumberCell(writer, Rounded(data.UnitsSold, 3));
        this.WriteNumberCell(writer, data.DateAcquired == null ? "VARIOUS" : data.DateAcquired.Value.ToShortDateString());
        this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(data.CostBasisPerUnit));
        this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(data.TotalCostBasis));
        this.WriteNumberCell(writer, data.DateSold.ToShortDateString());
        this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(data.SalePricePerUnit));
        this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(data.SaleProceeds));
        this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(GiveUpTheFractionalPennies(data.TotalGain)));
        writer.EndRow();
    }

    private void WriteNumberCell(ReportWriter writer, string text)
    {
        writer.StartCell();
        writer.WriteNumber(text);
        writer.EndCell();
    }

    private void GenerateCategories(ReportWriter writer)
    {
        TaxCategoryCollection taxCategories = new TaxCategoryCollection();
        List<TaxCategory>? list = taxCategories.GenerateGroups(this.Money, this.InvestmentsOnly, this.StartDate, this.EndDate);

        if (list == null)
        {
            writer.WriteParagraph("You have not associated any categories with tax categories.");
            writer.WriteParagraph("Please use the Category Properties dialog to associate tax categories then try again.");
            return;
        }

        writer.WriteHeading("Tax Categories");
        writer.StartTable();
        writer.StartColumnDefinitions();
        for (int i = 0; i < 3; i++)
        {
            writer.WriteColumnDefinition("auto", 100, double.MaxValue);
        }
        writer.EndColumnDefinitions();

        writer.StartHeaderRow();
        writer.StartCell();
        writer.WriteParagraph("Category");
        writer.EndCell();
        this.WriteNumberCell(writer, "Amount");
        this.WriteNumberCell(writer, "Tax Excempt");
        writer.EndHeaderRow();

        writer.StartRow();
        writer.StartCell();
        writer.WriteParagraph("Sales Tax");
        writer.EndCell();
        writer.StartCell();
        writer.WriteNumber(this.GetFormattedNormalizedAmount(this.GetSalesTax()), FontStyle.Normal, FontWeight.Bold, null);
        writer.EndCell();
        writer.EndRow();

        foreach (TaxCategory tc in list)
        {
            writer.StartHeaderRow();
            writer.StartCell();
            writer.WriteParagraph(tc.Name);
            writer.EndCell();
            writer.StartCell();
            writer.EndCell();
            writer.EndHeaderRow();

            decimal sum = 0;
            foreach (KeyValuePair<string, List<Transaction>> subtotal in tc.Groups)
            {
                writer.StartRow();
                writer.StartCell();
                writer.WriteParagraph(subtotal.Key);
                writer.EndCell();

                decimal value = 0;
                decimal taxExempt = 0;
                foreach (Transaction t in subtotal.Value)
                {
                    if (t.Investment?.Security != null && t.Investment.Security.Taxable == YesNo.No)
                    {
                        taxExempt += t.Amount;
                    }
                    else
                    {
                        value += t.Amount;
                    }
                }

                if (tc.DefaultSign < 0)
                {
                    value *= -1;
                }

                this.WriteNumberCell(writer, this.GetFormattedNormalizedAmount(value));
                writer.StartCell();
                if (taxExempt > 0)
                {
                    writer.WriteNumber(this.GetFormattedNormalizedAmount(taxExempt));
                }
                writer.EndCell();
                writer.EndRow();
                sum += value;
            }

            writer.StartRow();
            writer.StartCell();
            writer.EndCell();
            writer.StartCell();
            writer.WriteNumber(this.GetFormattedNormalizedAmount(sum), FontStyle.Normal, FontWeight.Bold, null);
            writer.EndCell();
            writer.EndRow();
        }

        writer.EndTable();
    }

    private static string Rounded(decimal value, int decimals)
    {
        // a decimal keeps its scale ("23.000"); a double prints "23"
        decimal rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        return ((double)rounded).ToString();
    }

    /// <summary>
    /// Rounds up, so as not to owe the IRS the half pennies: a rounding adjustment is not worth filing for a few pennies.
    /// </summary>
    private static decimal GiveUpTheFractionalPennies(decimal x) => Math.Ceiling(x * 100) / 100;

    // ---------------------------------------------------------------- remembered options (the file WPF uses)

    /// <summary>
    /// Shares <c>Reports/TaxReportState.xml</c> with WPF. ReportYear is the start date's year, as WPF writes it
    /// (for a fiscal year, the year before the one it is named after).
    /// </summary>
    public class TaxReportState
    {
        public int FiscalYearStart { get; set; }

        public bool InvestmentsOnly { get; set; }

        public bool ConsolidateOnDateSold { get; set; }

        public int ReportYear { get; set; }
    }

    /// <inheritdoc />
    protected override object? GetState() => new TaxReportState
    {
        FiscalYearStart = this.FiscalYearStart,
        InvestmentsOnly = this.InvestmentsOnly,
        ConsolidateOnDateSold = this.ConsolidateOnDateSold,
        ReportYear = this.StartDate.Year,
    };

    /// <inheritdoc />
    protected override void ApplyState(object state)
    {
        if (state is TaxReportState saved)
        {
            this.InvestmentsOnly = saved.InvestmentsOnly;
            this.ConsolidateOnDateSold = saved.ConsolidateOnDateSold;
            // the fiscal year start comes from the file's settings; the saved year is its start date's year
            if (saved.ReportYear > 0)
            {
                this.SetYear(saved.FiscalYearStart > 0 ? saved.ReportYear + 1 : saved.ReportYear);
            }
        }
    }

}
