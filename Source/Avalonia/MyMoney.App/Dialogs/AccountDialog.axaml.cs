using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using MyMoney.App.Views;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>
/// An account's properties: name, numbers, description, type, tax status, opening balance, currency, web site,
/// reconcile warning, closed and last download date. Ported from the WPF AccountDialog; OK applies them to the account.
/// Not ported yet: the online account (bank downloads) and the account aliases.
/// </summary>
public partial class AccountDialog : Window
{
    private readonly MoneyData? money;
    private readonly Account? account;
    private bool saved;

    /// <summary>Required by the XAML loader.</summary>
    public AccountDialog()
    {
        this.InitializeComponent();
        // TextChanged comes after the change; these keep OK and the rate right as soon as the text is set
        this.AccountNameBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                this.UpdateOk();
            }
        };
        this.CurrencyBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutoCompleteBox.TextProperty)
            {
                this.UpdateRateText();
            }
        };
    }

    private AccountDialog(MoneyData money, Account account)
        : this()
    {
        this.money = money;
        this.account = account;
        // as in WPF: loans have their own dialog and CategoryFund is no longer used
        this.AccountTypeCombo.ItemsSource = Enum.GetValues<AccountType>().Where(t => t != AccountType.Loan && t != AccountType.CategoryFund).ToList();
        this.AccountTypeCombo.SelectedItem = account.Type;
        this.TaxStatusCombo.ItemsSource = Enum.GetValues<TaxStatus>().ToList();
        this.TaxStatusCombo.SelectedItem = account.TaxStatus;
        this.CurrencyBox.ItemsSource = Enum.GetNames<Walkabout.StockQuotes.CurrencyCode>().Order(StringComparer.Ordinal).ToList();

        this.AccountNameBox.Text = account.Name ?? string.Empty;
        this.AccountNumberBox.Text = account.AccountId ?? string.Empty;
        // OfxAccountId falls back to AccountId; only show it when it differs
        this.OnlineAccountIdBox.Text = account.OfxAccountId != account.AccountId ? account.OfxAccountId ?? string.Empty : string.Empty;
        this.AccountDescriptionBox.Text = account.Description ?? string.Empty;
        this.OpeningBalanceBox.Text = account.OpeningBalance.ToString("N2", CultureInfo.CurrentCulture);
        this.CurrencyBox.Text = account.Currency ?? string.Empty;
        this.WebSiteBox.Text = account.WebSite ?? string.Empty;
        this.ReconcileWarningBox.Text = account.ReconcileWarning.ToString(CultureInfo.CurrentCulture);
        this.ClosedBox.IsChecked = account.IsClosed;
        this.LastDownloadBox.Text = account.LastSync == DateTime.MinValue ? string.Empty : account.LastSync.ToShortDateString();
        this.UpdateRateText();
        this.UpdateOk();
        this.Opened += (_, _) => this.AccountNameBox.Focus();
    }

    /// <summary>
    /// Shows the properties of <paramref name="account"/>; returns true when they were changed (OK).
    /// For a new account, pass a new <see cref="Account"/> and add it to the file when this returns true.
    /// </summary>
    public static async Task<bool> EditAsync(MoneyData money, Account account)
    {
        AccountDialog dialog = new AccountDialog(money, account);
        await Modal.ShowAsync(dialog);
        return dialog.saved;
    }

    private void ShowError(string message)
    {
        this.AccountErrorText.Text = message;
        this.AccountErrorText.IsVisible = true;
    }

    private void UpdateOk()
    {
        string name = this.AccountNameBox.Text ?? string.Empty;
        bool invalid = name.IndexOfAny(Accounts.InvalidNameChars) >= 0;
        this.AccountNameBox.Background = invalid ? Brushes.IndianRed : null;
        ToolTip.SetTip(this.AccountNameBox, invalid ? Walkabout.Properties.Resources.AccountNameValidChars : null);
        this.AccountOkButton.IsEnabled = name.Trim().Length > 0 && !invalid;
    }

    /// <summary>Shows the exchange rate of the chosen currency, when the file has one (as WPF does).</summary>
    private void UpdateRateText()
    {
        string symbol = this.CurrencyBox.Text?.Trim() ?? string.Empty;
        Currency? c = symbol.Length == 0 ? null : this.money?.Currencies.FindCurrency(symbol);
        this.CurrencyRateText.Text = c != null && !c.IsUSD && c.Ratio != 0 ? string.Format(CultureInfo.CurrentCulture, "$US {0:N2}", c.Ratio) : string.Empty;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.account == null || !this.AccountOkButton.IsEnabled)
        {
            return;
        }
        string name = this.AccountNameBox.Text!.Trim();
        if (this.money.Accounts.FindAccount(name) is Account other && other != this.account && !other.IsDeleted)
        {
            this.ShowError($"There is already an account named \"{name}\".");
            return;
        }
        if (!decimal.TryParse(this.OpeningBalanceBox.Text?.Trim() is { Length: > 0 } ob ? ob : "0", NumberStyles.Currency, CultureInfo.CurrentCulture, out decimal openingBalance))
        {
            this.ShowError($"'{this.OpeningBalanceBox.Text}' is not an amount.");
            return;
        }
        if (!int.TryParse(this.ReconcileWarningBox.Text?.Trim() is { Length: > 0 } rw ? rw : "0", NumberStyles.Integer, CultureInfo.CurrentCulture, out int reconcileWarning) || reconcileWarning < 0)
        {
            this.ShowError($"'{this.ReconcileWarningBox.Text}' is not a number of months.");
            return;
        }
        DateTime lastSync = this.account.LastSync;
        string lastDownload = this.LastDownloadBox.Text?.Trim() ?? string.Empty;
        if (lastDownload.Length == 0)
        {
            lastSync = DateTime.MinValue;
        }
        else if (!DateTime.TryParse(lastDownload, CultureInfo.CurrentCulture, DateTimeStyles.None, out lastSync))
        {
            this.ShowError($"'{lastDownload}' is not a date.");
            return;
        }
        string currency = (this.CurrencyBox.Text?.Trim() ?? string.Empty).ToUpperInvariant();
        if (currency.Length > 0 && !Enum.TryParse<Walkabout.StockQuotes.CurrencyCode>(currency, out _))
        {
            this.ShowError($"'{currency}' is not a currency code: pick one from the list, or leave it empty.");
            return;
        }

        Account a = this.account;
        a.Name = name;
        a.AccountId = this.AccountNumberBox.Text?.Trim() ?? string.Empty;
        string ofxId = this.OnlineAccountIdBox.Text?.Trim() ?? string.Empty;
        a.OfxAccountId = ofxId.Length == 0 ? null : ofxId;
        a.Description = this.AccountDescriptionBox.Text ?? string.Empty;
        if (this.AccountTypeCombo.SelectedItem is AccountType type)
        {
            a.Type = type;
        }
        a.OpeningBalance = openingBalance;
        a.Currency = currency.Length == 0 ? null : currency;
        a.WebSite = this.WebSiteBox.Text?.Trim() ?? string.Empty;
        a.ReconcileWarning = reconcileWarning;
        a.LastSync = lastSync;

        // the tax status setter changes the flags without raising a change, so set them through Flags, as WPF does
        Account flags = new Account { Flags = a.Flags };
        if (this.TaxStatusCombo.SelectedItem is TaxStatus status)
        {
            flags.TaxStatus = status;
        }
        flags.IsClosed = this.ClosedBox.IsChecked == true;
        a.Flags = flags.Flags;

        if (currency.Length > 0)
        {
            AddCurrency(this.money, currency);
        }
        this.saved = true;
        this.Close();
    }

    /// <summary>Adds <paramref name="symbol"/> to the file's currencies when missing, named as WPF names it.</summary>
    private static void AddCurrency(MoneyData money, string symbol)
    {
        if (money.Currencies.FindCurrency(symbol) != null)
        {
            return;
        }
        Currency c = new Currency { Symbol = symbol, Ratio = 1 };
        (string Symbol, string Culture, string Name) found = CurrenciesView.CurrencyCultures.FirstOrDefault(x => x.Symbol == symbol);
        if (found.Symbol != null)
        {
            c.Name = found.Name;
            c.CultureCode = symbol == "USD" ? "en-US" : found.Culture;
        }
        money.Currencies.AddCurrency(c);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
