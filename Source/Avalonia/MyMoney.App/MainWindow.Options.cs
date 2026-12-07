using System;
using Avalonia.Interactivity;
using MyMoney.App.Dialogs;
using Walkabout.Configuration;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace MyMoney.App;

/// <summary>View > Options… and Toggle Theme, and putting the open file's settings into effect.</summary>
public partial class MainWindow
{
    /// <summary>
    /// View > Options…: the settings of this computer (saved in the WPF settings file) and of the open file (saved in
    /// the <c>.settings</c> file WPF keeps next to it), applied when OK is clicked.
    /// </summary>
    private async void OnOptionsClick(object? sender, RoutedEventArgs e)
    {
        DatabaseSettings? fileSettings = null;
        if (this.database != null)
        {
            try
            {
                fileSettings = DatabaseSettings.LoadFrom(this.database);
            }
            catch (Exception ex)
            {
                this.ShowMessage($"Could not read the file's settings: {ex.Message}");
            }
        }
        if (!await OptionsDialog.EditAsync(AppSettings.Current, fileSettings, this.money?.Currencies.GetCurrencies() ?? []))
        {
            return;
        }
        AppSettings.Save();
        Themes.Apply(AppSettings.Current?.Theme);
        if (fileSettings != null)
        {
            try
            {
                fileSettings.Save();
            }
            catch (Exception ex)
            {
                await MessageDialog.ShowAsync(new MessageRequest(ex.Message, "Error saving updated database settings", ex.ToString(), MessageBoxButton.OK, MessageBoxImage.Error));
            }
            this.ApplyFileSettings(fileSettings);
        }
    }

    /// <summary>View > Toggle Theme (Ctrl+L, as in WPF): switches between the light and dark theme and remembers it.</summary>
    private void OnToggleThemeClick(object? sender, RoutedEventArgs e)
    {
        string theme = Themes.Toggled;
        if (AppSettings.Current is { } settings)
        {
            settings.Theme = theme;
            AppSettings.Save();
        }
        Themes.Apply(theme);
    }

    /// <summary>Puts the open file's settings into effect: the display currency, showing currencies, rentals and the fiscal year.</summary>
    private void ApplyFileSettings(DatabaseSettings? settings = null)
    {
        if (this.money == null || this.database == null)
        {
            return;
        }
        if (settings == null)
        {
            try
            {
                settings = DatabaseSettings.LoadFrom(this.database);
            }
            catch (Exception)
            {
                settings = new DatabaseSettings(); // an unreadable settings file means the defaults
            }
        }
        // WPF's ApplyDisplayCurrency: the display currency, else USD
        Currency? display = this.money.Currencies.FindCurrencyOrDefault(settings.DisplayCurrency);
        if (display.Symbol != this.money.Currencies.DefaultCurrency.Symbol)
        {
            this.money.Currencies.DefaultCurrency = display;
            this.money.Accounts.OnDefaultCurrencyChanged();
        }
        this.Accounts.ShowCurrency = settings.ShowCurrency;
        this.ShowRentals(settings.RentalManagement);
        this.chartFiscalYearStart = null;
        this.SetChartsDirty();
    }
}
