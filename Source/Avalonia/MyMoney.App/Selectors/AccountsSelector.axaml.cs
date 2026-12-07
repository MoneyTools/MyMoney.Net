using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Utilities;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>
/// The accounts with their balances, open ones only unless "Show closed accounts" is checked. Its context menu edits
/// an account's properties, adds an account or a loan, and deletes an account, as in WPF.
/// </summary>
public partial class AccountsSelector : UserControl
{
    private MoneyData? money;

    /// <summary>Creates the selector.</summary>
    public AccountsSelector()
    {
        this.InitializeComponent();
        this.UpdateMenu();
    }

    /// <summary>Raised when an account is picked.</summary>
    public event Action<Account>? Selected;

    /// <summary>Raised after an account is deleted and no other account was left to select.</summary>
    public event Action? SelectionCleared;

    /// <summary>Raised by Import CSV… with the selected account.</summary>
    public event Action<Account>? ImportCsvRequested;

    /// <summary>Raised by Edit CSV Mapping… with the selected account.</summary>
    public event Action<Account>? EditCsvMappingRequested;

    /// <summary>Raised by Balance account.</summary>
    public event Action<Account>? BalanceRequested;

    /// <summary>Raised by View Transfers To This Account.</summary>
    public event Action<Account>? ViewTransfersRequested;

    /// <summary>The first month of the file's fiscal year (0 for January), for TXF exports. Set by the window.</summary>
    public Func<int>? FiscalYearStart { get; set; }

    /// <summary>Whether an account has a saved CSV mapping (Edit CSV Mapping… is enabled only then, as in WPF).</summary>
    public Func<Account, bool>? HasCsvMapping { get; set; }

    /// <summary>Raised after an account's properties change (its balance may have too).</summary>
    public event Action<Account>? AccountChanged;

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

    /// <summary>The picked account, or null.</summary>
    public Account? SelectedAccount
    {
        get => this.AccountList.SelectedItem as Account;
        set => this.AccountList.SelectedItem = value;
    }

    /// <summary>Whether closed accounts are listed ("Show closed accounts").</summary>
    public bool ShowClosed
    {
        get => this.ShowClosedBox.IsChecked == true;
        set => this.ShowClosedBox.IsChecked = value;
    }

    /// <summary>Whether each account shows its currency's flag and code (the file's "Show currency" option, on by default as in WPF).</summary>
    public static readonly StyledProperty<bool> ShowCurrencyProperty = AvaloniaProperty.Register<AccountsSelector, bool>(nameof(ShowCurrency), true);

    /// <inheritdoc cref="ShowCurrencyProperty"/>
    public bool ShowCurrency
    {
        get => this.GetValue(ShowCurrencyProperty);
        set => this.SetValue(ShowCurrencyProperty, value);
    }

    /// <summary>Lists the accounts again (after one is added, closed or renamed), keeping the selection.</summary>
    public void Refresh()
    {
        Account? selected = this.SelectedAccount;
        bool showClosed = this.ShowClosedBox.IsChecked == true;
        this.AccountList.ItemsSource = this.money?.Accounts.GetAccounts(!showClosed)
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (selected != null)
        {
            this.AccountList.SelectedItem = selected;
        }
        this.UpdateMenu();
    }

    private void OnShowClosedChanged(object? sender, RoutedEventArgs e) => this.Refresh();

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        this.UpdateMenu();
        if (this.SelectedAccount is Account account && e.AddedItems.Count > 0)
        {
            this.Selected?.Invoke(account);
        }
    }

    /// <summary>Edits the selected account's properties (a loan's in the loan dialog); returns true when they changed.</summary>
    public async Task<bool> EditSelectedAsync()
    {
        if (this.money == null || this.SelectedAccount is not Account a)
        {
            return false;
        }
        bool changed = a.Type == AccountType.Loan ? await LoanDialog.EditAsync(this.money, a) : await AccountDialog.EditAsync(this.money, a);
        if (changed)
        {
            _ = this.money.Rebalance(a);
            this.Refresh();
            this.AccountChanged?.Invoke(a);
        }
        return changed;
    }

    /// <summary>Asks for a new account (a loan when <paramref name="loan"/>), adds it and selects it; null when cancelled.</summary>
    public async Task<Account?> AddAccountAsync(bool loan)
    {
        if (this.money == null)
        {
            return null;
        }
        Account a = new Account { Type = loan ? AccountType.Loan : AccountType.Checking };
        if (!(loan ? await LoanDialog.EditAsync(this.money, a) : await AccountDialog.EditAsync(this.money, a)))
        {
            return null;
        }
        this.money.Accounts.AddAccount(a);
        _ = this.money.Rebalance(a); // so the balance includes the opening balance
        if (a.IsClosed && this.ShowClosedBox.IsChecked != true)
        {
            this.ShowClosedBox.IsChecked = true;
        }
        this.Refresh();
        this.SelectedAccount = a;
        return a;
    }

    /// <summary>
    /// Deletes the selected account after asking, as WPF does, then selects the account below it (or above it).
    /// Returns true when it was deleted.
    /// </summary>
    public async Task<bool> DeleteSelectedAsync()
    {
        if (this.money == null || this.SelectedAccount is not Account account)
        {
            return false;
        }
        MessageBoxResult answer = await MessageDialog.ShowAsync(new MessageRequest(
            $"Are you sure you want to delete account '{account.Name}'?\nThis is not undoable operation.",
            "Delete Account: " + account.Name, null, MessageBoxButton.YesNo, MessageBoxImage.Question));
        if (answer != MessageBoxResult.Yes)
        {
            return false;
        }
        List<Account> shown = (this.AccountList.ItemsSource as IEnumerable<Account>)?.ToList() ?? [];
        int index = shown.IndexOf(account);
        Account? next = index >= 0 && index + 1 < shown.Count ? shown[index + 1] : index > 0 ? shown[index - 1] : null;
        this.money.Accounts.RemoveAccount(account);
        this.AccountList.SelectedItem = null;
        this.Refresh();
        if (next != null)
        {
            this.SelectedAccount = next;
        }
        else
        {
            this.SelectionCleared?.Invoke();
        }
        return true;
    }

    /// <summary>Enables the menu items that need a file or a selected account.</summary>
    private void UpdateMenu()
    {
        bool hasFile = this.money != null;
        bool hasAccount = hasFile && this.SelectedAccount != null;
        this.AccountPropertiesItem.IsEnabled = hasAccount;
        this.ImportCsvItem.IsEnabled = hasAccount;
        this.EditCsvMappingItem.IsEnabled = hasAccount && this.HasCsvMapping?.Invoke(this.SelectedAccount!) == true;
        this.DeleteAccountItem.IsEnabled = hasAccount;
        this.ViewTransfersItem.IsEnabled = hasAccount;
        this.BalanceAccountItem.IsEnabled = hasAccount;
        this.ExportAccountItem.IsEnabled = hasAccount;
        this.ExportListItem.IsEnabled = hasFile;
        this.NewAccountItem.IsEnabled = hasFile;
        this.NewLoanItem.IsEnabled = hasFile;
    }

    private async void OnPropertiesClick(object? sender, RoutedEventArgs e) => await this.EditSelectedAsync();

    private void OnImportCsvClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedAccount is Account a)
        {
            this.ImportCsvRequested?.Invoke(a);
        }
    }

    private void OnBalanceClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedAccount is Account a)
        {
            this.BalanceRequested?.Invoke(a);
        }
    }

    private void OnViewTransfersClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedAccount is Account a)
        {
            this.ViewTransfersRequested?.Invoke(a);
        }
    }

    private async void OnExportAccountClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null && this.SelectedAccount is Account a)
        {
            await Importing.AccountExport.ExportAccountAsync(this.money, a, this.FiscalYearStart?.Invoke() ?? 0);
        }
    }

    private void OnExportListClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            Importing.AccountExport.ExportListPrompt(this.money);
        }
    }

    private void OnEditCsvMappingClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedAccount is Account a)
        {
            this.EditCsvMappingRequested?.Invoke(a);
        }
    }

    /// <summary>Updates which menu items are enabled (after a CSV mapping is saved, for example).</summary>
    public void RefreshMenu() => this.UpdateMenu();

    private async void OnNewAccountClick(object? sender, RoutedEventArgs e) => await this.AddAccountAsync(loan: false);

    private async void OnNewLoanClick(object? sender, RoutedEventArgs e) => await this.AddAccountAsync(loan: true);

    private async void OnDeleteClick(object? sender, RoutedEventArgs e) => await this.DeleteSelectedAsync();

    private async void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<ListBoxItem>(includeSelf: true) != null)
        {
            await this.EditSelectedAsync();
        }
    }
}
