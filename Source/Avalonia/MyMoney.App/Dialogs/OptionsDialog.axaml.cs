using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Configuration;
using Walkabout.Data;
using Walkabout.Utilities;

namespace MyMoney.App.Dialogs;

/// <summary>
/// View > Options…, ported from WPF's Options panel: the settings of this computer (theme, transfer search days,
/// accepting reconciled transactions, sounds, OFX encoding) and of the open file (fiscal year, display currency,
/// showing currencies, rental management). OK writes them into the settings objects given; the caller saves them.
/// The password WPF shows here is only for SQL Server and XML files, which the app doesn't open.
/// </summary>
public partial class OptionsDialog : Window
{
    private readonly Settings? settings;
    private readonly DatabaseSettings? fileSettings;
    private readonly IList<Currency> currencies;
    private bool ok;

    public OptionsDialog() : this(null, null, [])
    {
    }

    private OptionsDialog(Settings? settings, DatabaseSettings? fileSettings, IList<Currency> currencies)
    {
        this.InitializeComponent();
        this.settings = settings;
        this.fileSettings = fileSettings;
        this.currencies = currencies;

        this.ThemeCombo.ItemsSource = Themes.All;
        this.ThemeCombo.SelectedItem = Themes.All.Contains(settings?.Theme) ? settings!.Theme : Themes.Light; // WPF reads anything else as Light
        this.TransferDaysBox.Text = (settings?.TransferSearchDays is > 0 ? settings.TransferSearchDays : 5).ToString(CultureInfo.CurrentCulture);
        this.AcceptReconciledCheckBox.IsChecked = settings?.AcceptReconciled == true;
        this.PlaySoundsCheckBox.IsChecked = settings?.PlaySounds == true;
        this.OfxUtf8CheckBox.IsChecked = settings?.ImportOFXAsUTF8 == true;
        this.AppSection.IsEnabled = settings != null;

        this.FiscalYearCombo.ItemsSource = Enumerable.Range(1, 12).Select(m => new DateTime(2000, m, 1).ToString("MMMM", CultureInfo.CurrentCulture)).ToList();
        // USD is always an option, as in WPF
        List<string> symbols = currencies.Select(c => c.Symbol).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        if (!symbols.Contains("USD"))
        {
            symbols.Insert(0, "USD");
        }
        this.CurrencyCombo.ItemsSource = symbols;
        if (fileSettings != null)
        {
            this.FiscalYearCombo.SelectedIndex = Math.Clamp(fileSettings.FiscalYearStart, 0, 11);
            this.CurrencyCombo.SelectedItem = symbols.Contains(fileSettings.DisplayCurrency) ? fileSettings.DisplayCurrency : "USD";
            this.ShowCurrencyCheckBox.IsChecked = fileSettings.ShowCurrency;
            this.RentalCheckBox.IsChecked = fileSettings.RentalManagement;
        }
        this.FileSection.IsEnabled = fileSettings != null;
        this.NoFileText.IsVisible = fileSettings == null;
    }

    /// <summary>
    /// Shows the options of <paramref name="settings"/> (null: this computer's can't be changed, as in tests) and of the open
    /// file's <paramref name="fileSettings"/> (null when no file is open). Returns whether OK changed them.
    /// </summary>
    public static async Task<bool> EditAsync(Settings? settings, DatabaseSettings? fileSettings, IList<Currency> currencies)
    {
        OptionsDialog dialog = new OptionsDialog(settings, fileSettings, currencies);
        await Modal.ShowAsync(dialog);
        return dialog.ok;
    }

    /// <summary>WPF's culture line: what a US dollar is in the currency, in its culture.</summary>
    private void OnCurrencyChanged(object? sender, SelectionChangedEventArgs e)
    {
        string? symbol = this.CurrencyCombo.SelectedItem as string;
        Currency? currency = this.currencies.FirstOrDefault(c => c.Symbol == symbol);
        if (currency == null)
        {
            this.CurrencyInfoText.Text = symbol == "USD" ? "US Dollar" : string.Empty;
            return;
        }
        CultureInfo culture = StringHelpers.GetDefaultCultureInfo(currency.CultureCode);
        this.CurrencyInfoText.Text = $"{currency.Name}: $1 USD = {string.Format(culture, "{0:C}", currency.Ratio)} in {currency.CultureCode} {culture.DisplayName}";
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        int days = 0;
        if (this.settings != null && (!int.TryParse(this.TransferDaysBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out days) || days <= 0))
        {
            this.OptionsErrorText.Text = "The transfer search days must be a whole number greater than zero.";
            this.OptionsErrorText.IsVisible = true;
            return;
        }
        if (this.settings != null)
        {
            this.settings.Theme = this.ThemeCombo.SelectedItem as string ?? Themes.System;
            this.settings.TransferSearchDays = days;
            this.settings.AcceptReconciled = this.AcceptReconciledCheckBox.IsChecked == true;
            this.settings.PlaySounds = this.PlaySoundsCheckBox.IsChecked == true;
            this.settings.ImportOFXAsUTF8 = this.OfxUtf8CheckBox.IsChecked == true;
        }
        if (this.fileSettings != null)
        {
            this.fileSettings.FiscalYearStart = Math.Max(0, this.FiscalYearCombo.SelectedIndex);
            this.fileSettings.DisplayCurrency = this.CurrencyCombo.SelectedItem as string ?? "USD";
            this.fileSettings.ShowCurrency = this.ShowCurrencyCheckBox.IsChecked == true;
            this.fileSettings.RentalManagement = this.RentalCheckBox.IsChecked == true;
        }
        this.ok = true;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
