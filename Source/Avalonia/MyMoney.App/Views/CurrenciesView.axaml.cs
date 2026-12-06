using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Views;

/// <summary>View > Currencies: the currencies accounts can be in, with their ratio to the US dollar.</summary>
public partial class CurrenciesView : UserControl
{
    private MoneyData? money;

    public CurrenciesView()
    {
        this.InitializeComponent();
        // grid columns are not named elements: find them by header
        DataGridAutoCompleteColumn Column(string header) => this.CurrencyGrid.Columns.OfType<DataGridAutoCompleteColumn>().Single(c => (string?)c.Header == header);
        Column("Symbol").Suggestions = () => CurrencyCultures.Select(c => c.Symbol).Distinct();
        Column("Culture").Suggestions = () => CurrencyCultures.Select(c => c.Culture);
    }

    /// <summary>Raised with a message for the status bar.</summary>
    public event Action<string>? Message;

    /// <summary>The open file, or null.</summary>
    public MoneyData? Money
    {
        get => this.money;
        set
        {
            this.money = value;
            this.Refresh();
        }
    }

    /// <summary>The currencies listed.</summary>
    public IReadOnlyList<Currency> Currencies => this.CurrencyGrid.ItemsSource as IReadOnlyList<Currency> ?? [];

    /// <summary>Every specific culture with a currency of its own: its ISO symbol, culture code and currency name (as WPF lists them).</summary>
    public static IReadOnlyList<(string Symbol, string Culture, string Name)> CurrencyCultures { get; } =
        CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(ci => (Culture: ci, Region: new RegionInfo(ci.Name)))
            .Where(x => x.Region.ISOCurrencySymbol.Length == 3) // rules out regions with no single currency
            .Select(x => (x.Region.ISOCurrencySymbol, x.Culture.Name, x.Region.CurrencyEnglishName))
            .OrderBy(x => x.ISOCurrencySymbol + x.CurrencyEnglishName, StringComparer.Ordinal)
            .ToList();

    /// <summary>Commits any cell being edited.</summary>
    public void CommitEdit() => this.CurrencyGrid.CommitEdit();

    /// <summary>Lists the currencies again, keeping the selection.</summary>
    public void Refresh()
    {
        object? selected = this.CurrencyGrid.SelectedItem;
        this.CurrencyGrid.ItemsSource = this.money?.Currencies.GetCurrencies().Where(c => !c.IsDeleted)
            .OrderBy(c => c.Symbol, StringComparer.OrdinalIgnoreCase).ToList();
        this.CurrencyGrid.SelectedItem = selected;
    }

    private void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        ExplicitCommit.OnCellEditEnding(e, this.Message);
        if (!e.Cancel && e.EditAction == DataGridEditAction.Commit && (string?)e.Column.Header == "Symbol" && e.Row.DataContext is Currency currency)
        {
            // a known symbol fills in what is still blank, as the WPF combo boxes do
            string symbol = currency.Symbol?.Trim().ToUpperInvariant() ?? string.Empty;
            (string Symbol, string Culture, string Name) match = CurrencyCultures.FirstOrDefault(c => c.Symbol == symbol);
            if (match.Symbol != null)
            {
                if (string.IsNullOrEmpty(currency.CultureCode))
                {
                    currency.CultureCode = match.Culture;
                }
                if (string.IsNullOrEmpty(currency.Name) || currency.Name == "New currency")
                {
                    currency.Name = match.Name;
                }
            }
        }
    }

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null)
        {
            return;
        }
        this.CommitEdit();
        Currency currency = new Currency { Name = "New currency", Ratio = 1, LastRatio = 1 };
        this.money.Currencies.AddCurrency(currency);
        this.Refresh();
        this.CurrencyGrid.SelectedItem = currency;
        this.CurrencyGrid.ScrollIntoView(currency, null);
        this.CurrencyGrid.CurrentColumn = this.CurrencyGrid.Columns[0];
        Dispatcher.UIThread.Post(() => this.CurrencyGrid.BeginEdit(), DispatcherPriority.Loaded);
    }

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.CurrencyGrid.SelectedItem is not Currency currency)
        {
            return;
        }
        this.CommitEdit();
        if (MessageBoxEx.Show($"Delete the currency '{currency.Symbol}'?", "Delete currency", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            this.money.Currencies.RemoveCurrency(currency);
            this.Refresh();
        }
    }
}
