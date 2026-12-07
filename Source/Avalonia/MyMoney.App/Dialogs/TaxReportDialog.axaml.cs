using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace MyMoney.App.Dialogs;

/// <summary>The options of a tax export, ported from the WPF TaxReportDialog: year, fiscal start month, consolidation.</summary>
public partial class TaxReportDialog : Window
{
    private bool ok;

    public TaxReportDialog()
    {
        this.InitializeComponent();
        this.FiscalStartMonthCombo.ItemsSource = Enumerable.Range(1, 12)
            .Select(m => CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(m)).ToList();
        this.YearText.Text = DateTime.Now.Year.ToString(CultureInfo.CurrentCulture);
        this.YearText.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                this.TaxOkButton.IsEnabled = int.TryParse(this.YearText.Text ?? string.Empty, out int _);
            }
        };
        this.Opened += (_, _) => this.YearText.Focus();
    }

    /// <summary>The year: two digits mean 20xx, as in WPF.</summary>
    public int Year => int.TryParse(this.YearText.Text, out int year) ? (year < 100 ? year + 2000 : year) : 0;

    /// <summary>The fiscal year's first month, 0 for January.</summary>
    public int Month
    {
        get => this.FiscalStartMonthCombo.SelectedIndex;
        set => this.FiscalStartMonthCombo.SelectedIndex = Math.Clamp(value, 0, 11);
    }

    /// <summary>Whether sales are grouped by the date sold rather than the date acquired.</summary>
    public bool ConsolidateSecuritiesOnDateSold => this.ConsolidateSecuritiesCombo.SelectedIndex > 0;

    /// <summary>Whether only investment income is reported.</summary>
    public bool InvestmentsOnly => this.InvestmentsOnlyCheckBox.IsChecked == true;

    /// <summary>
    /// Asks for the options, starting at fiscal month <paramref name="month"/>; null when cancelled.
    /// <paramref name="showInvestmentsOnly"/>: whether the Investments Only choice applies.
    /// </summary>
    public static async Task<TaxReportDialog?> AskAsync(int month, bool showInvestmentsOnly = true)
    {
        TaxReportDialog dialog = new TaxReportDialog { Month = month };
        dialog.InvestmentsOnlyCheckBox.IsVisible = showInvestmentsOnly;
        await Modal.ShowAsync(dialog);
        return dialog.ok ? dialog : null;
    }

    /// <summary>The first day of the tax year chosen: a fiscal year starting after January ends in the year typed.</summary>
    public DateTime StartDate
    {
        get
        {
            DateTime start = new DateTime(this.Year, this.Month + 1, 1);
            return this.Month > 0 ? start.AddYears(-1) : start;
        }
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        this.ok = true;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
