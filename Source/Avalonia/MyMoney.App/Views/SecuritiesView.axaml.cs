using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Views;

/// <summary>
/// View > Securities: every security (or the ones held now), editable, with the selected one's stock splits.
/// Mirrors the WPF SecuritiesView; quote downloads are not part of it yet.
/// </summary>
public partial class SecuritiesView : UserControl
{
    private MoneyData? money;
    private Security? created; // a new security stays listed until another is picked, though nothing holds it yet

    public SecuritiesView()
    {
        this.InitializeComponent();
    }

    /// <summary>Raised with a message for the status bar (why an edit was refused, for example).</summary>
    public event Action<string>? Message;

    /// <summary>Raised to show the transactions in a security.</summary>
    public event Action<Security>? ShowTransactions;

    /// <summary>Raised when another security is selected (the main window draws its price history).</summary>
    public event Action? SelectedChanged;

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

    /// <summary>The securities listed.</summary>
    public IReadOnlyList<Security> Securities => this.SecurityGrid.ItemsSource as IReadOnlyList<Security> ?? [];

    /// <summary>The selected security, or null.</summary>
    public Security? Selected
    {
        get => this.SecurityGrid.SelectedItem as Security;
        set
        {
            this.SecurityGrid.SelectedItem = value;
            if (value != null)
            {
                this.SecurityGrid.ScrollIntoView(value, null);
            }
        }
    }

    /// <summary>Commits any cell being edited.</summary>
    public void CommitEdit()
    {
        this.StockSplitGrid.CommitEdit();
        this.SecurityGrid.CommitEdit();
    }

    /// <summary>Lists the securities again (held ones unless "Show all" is checked, matching the filter), keeping the selection.</summary>
    public void Refresh()
    {
        Security? selected = this.Selected;
        if (this.money == null)
        {
            this.SecurityGrid.ItemsSource = null;
            this.ShowStockSplits(null);
            return;
        }
        IEnumerable<Security> securities = this.ShowAllSecuritiesBox.IsChecked == true ? this.money.Securities.GetSecurities() : this.money.GetOwnedSecurities();
        string filter = this.SecurityFilterBox.Text?.Trim() ?? string.Empty;
        if (filter.Length > 0)
        {
            securities = securities.Where(s => Contains(s.Name, filter) || Contains(s.Symbol, filter) || Contains(s.CuspId, filter));
        }
        List<Security> list = securities.Where(s => !s.IsDeleted)
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (this.created != null && !this.created.IsDeleted && !list.Contains(this.created))
        {
            list.Add(this.created);
        }
        this.SecurityGrid.ItemsSource = list;
        this.Selected = selected;
        this.UpdateButtons();
    }

    private static bool Contains(string? text, string part) => text?.Contains(part, StringComparison.CurrentCultureIgnoreCase) == true;

    private void OnFilterChanged(object? sender, TextChangedEventArgs e) => this.Refresh();

    private void OnShowAllChanged(object? sender, RoutedEventArgs e) => this.Refresh();

    private void OnSecuritySelected(object? sender, SelectionChangedEventArgs e)
    {
        this.ShowStockSplits(this.Selected);
        this.UpdateButtons();
        this.SelectedChanged?.Invoke();
    }

    private void UpdateButtons()
    {
        this.DeleteSecurityButton.IsEnabled = this.SecurityTransactionsButton.IsEnabled = this.Selected != null;
    }

    private void OnSecurityCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit && (string?)e.Column.Header == "Symbol"
            && e.EditingElement is TextBox box && box.Text?.IndexOfAny([' ', '\t', '\r', '\n']) >= 0)
        {
            // as in WPF: quotes are looked up by symbol
            this.Message?.Invoke($"Symbol '{box.Text}' should not contain any spaces.");
            e.Cancel = true;
            return;
        }
        ExplicitCommit.OnCellEditEnding(e, this.Message);
    }

    private void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e) => ExplicitCommit.OnCellEditEnding(e, this.Message);

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null)
        {
            return;
        }
        this.CommitEdit();
        Security security = this.money.Securities.AddSecurity(new Security { Name = "New security", Taxable = YesNo.Yes });
        this.created = security;
        this.SecurityFilterBox.Text = string.Empty;
        this.Refresh();
        this.Selected = security;
        this.SecurityGrid.CurrentColumn = this.SecurityGrid.Columns[0];
        Avalonia.Threading.Dispatcher.UIThread.Post(() => this.SecurityGrid.BeginEdit(), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.Selected is not Security security)
        {
            return;
        }
        this.CommitEdit();
        if (this.IsInUse(security))
        {
            // as in WPF: a security in use stays; offer to show where
            if (MessageBoxEx.Show("This security is being used, do you want to see which transactions are using it?", "Security in use",
                MessageBoxButton.YesNo, MessageBoxImage.Error) == MessageBoxResult.Yes)
            {
                this.ShowTransactions?.Invoke(security);
            }
            return;
        }
        if (MessageBoxEx.Show($"Delete the security '{security.Name}'?", "Delete security", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }
        this.money.Securities.RemoveSecurity(security);
        this.Selected = null;
        this.Refresh();
    }

    private bool IsInUse(Security security)
    {
        foreach (Transaction t in this.money!.Transactions)
        {
            if (t.Investment?.Security == security)
            {
                return true;
            }
        }
        return false;
    }

    private void OnTransactionsClick(object? sender, RoutedEventArgs e)
    {
        if (this.Selected is Security security)
        {
            this.CommitEdit();
            this.ShowTransactions?.Invoke(security);
        }
    }

    private void OnSecurityDoubleTapped(object? sender, TappedEventArgs e)
    {
        // double-click on a read-only cell (% Change) jumps to the transactions; on others it edits
        if (this.SecurityGrid.CurrentColumn?.IsReadOnly == true)
        {
            this.OnTransactionsClick(sender, e);
        }
    }

    // ---------------------------------------------------------------- stock splits

    private void ShowStockSplits(Security? security)
    {
        this.StockSplitGrid.CommitEdit();
        this.StockSplitsPanel.IsVisible = security != null;
        this.StockSplitGrid.ItemsSource = security?.StockSplits;
        this.StockSplitsCaption.Text = security == null ? string.Empty : $"Stock splits of {security.Name}";
    }

    private void OnAddStockSplitClick(object? sender, RoutedEventArgs e)
    {
        if (this.Selected is not Security security)
        {
            return;
        }
        this.StockSplitGrid.CommitEdit();
        // added through the security's collection, which adds it to the file and links it to the security
        StockSplit split = new StockSplit { Date = DateTime.Today, Numerator = 2, Denominator = 1 };
        security.StockSplits.Add(split);
        this.StockSplitGrid.SelectedItem = split;
        this.StockSplitGrid.ScrollIntoView(split, null);
        this.StockSplitGrid.CurrentColumn = this.StockSplitGrid.Columns[0];
        Avalonia.Threading.Dispatcher.UIThread.Post(() => this.StockSplitGrid.BeginEdit(), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void OnDeleteStockSplitClick(object? sender, RoutedEventArgs e)
    {
        if (this.Selected is Security security && this.StockSplitGrid.SelectedItem is StockSplit split)
        {
            this.StockSplitGrid.CommitEdit();
            security.StockSplits.Remove(split);
        }
    }
}
