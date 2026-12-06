using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>The accounts with their balances, open ones only unless "Show closed accounts" is checked.</summary>
public partial class AccountsSelector : UserControl
{
    private MoneyData? money;

    /// <summary>Creates the selector.</summary>
    public AccountsSelector()
    {
        this.InitializeComponent();
    }

    /// <summary>Raised when an account is picked.</summary>
    public event Action<Account>? Selected;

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
    }

    private void OnShowClosedChanged(object? sender, RoutedEventArgs e) => this.Refresh();

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.SelectedAccount is Account account && e.AddedItems.Count > 0)
        {
            this.Selected?.Invoke(account);
        }
    }
}
