using System;
using System.Collections;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Walkabout.Data;

namespace MyMoney.App;

/// <summary>
/// Back and Forward (WPF's view history): the views shown, each with the transaction last selected in it. Back returns to
/// the view before (or, from a report, to the view it replaced), Forward goes again where Back came from.
/// </summary>
public partial class MainWindow
{
    private const int MaxHistory = 1000; // as WPF's view state stack

    private readonly List<HistoryEntry> history = [];
    private int historyIndex = -1;
    private bool restoringHistory;

    /// <summary>A view in the history: an account, category, payee or security, a list of transactions, or a pane.</summary>
    private sealed class HistoryEntry(object target, string? caption)
    {
        public object Target { get; } = target;
        public string? Caption { get; } = caption;
        public Transaction? Selected { get; set; }
    }

    /// <summary>How many views Back can return to, and Forward go to (for tests).</summary>
    public (int Back, int Forward) HistoryDepth => (Math.Max(0, this.historyIndex), this.history.Count - this.historyIndex - 1);

    private void InitializeNavigation()
    {
        this.Transactions.RowsShown += this.RecordTransactionsView;
        this.Transactions.SelectedRowChanged += row =>
        {
            // the row selected in the view the history is at; another view's rows (while one is shown) are not its
            if (!this.restoringHistory && this.historyIndex >= 0 && Equals(this.ShownTarget(), this.history[this.historyIndex].Target))
            {
                this.history[this.historyIndex].Selected = row;
            }
        };
        this.AddHandler(KeyDownEvent, this.OnNavigationKeyDown, RoutingStrategies.Tunnel);
        this.AddHandler(PointerPressedEvent, this.OnNavigationPointerPressed, RoutingStrategies.Tunnel);
        this.UpdateNavigationButtons();
    }

    /// <summary>Forgets the history (another file is open).</summary>
    private void ClearHistory()
    {
        this.history.Clear();
        this.historyIndex = -1;
        this.UpdateNavigationButtons();
    }

    /// <summary>What the content area shows, as a history target: null for what Back and Forward don't return to (a report, a search).</summary>
    private object? ShownTarget()
    {
        if (this.Transactions.IsVisible)
        {
            return (object?)this.Transactions.Account ?? this.Transactions.Subject;
        }
        if (this.LoansPane.IsVisible)
        {
            return this.LoansPane.Account;
        }
        foreach (Control pane in new Control[] { this.SecuritiesPane, this.CurrenciesPane, this.AliasesPane, this.DownloadPane })
        {
            if (pane.IsVisible)
            {
                return pane;
            }
        }
        return null;
    }

    private void RecordTransactionsView()
    {
        if (this.Transactions.IsVisible)
        {
            this.RecordView(this.Transactions.Subject is IList ? this.Transactions.Caption : null);
        }
    }

    /// <summary>Adds what is shown now to the history, unless it is already the current entry.</summary>
    private void RecordView(string? caption = null)
    {
        if (this.restoringHistory)
        {
            return;
        }
        if (this.ShownTarget() is not object target || (this.historyIndex >= 0 && Equals(this.history[this.historyIndex].Target, target)))
        {
            // a report or a search (Back returns to the view it replaced), or the same view filtered or shown again
            this.UpdateNavigationButtons();
            return;
        }
        // a new view: what Forward could go to is forgotten, as in a browser
        this.history.RemoveRange(this.historyIndex + 1, this.history.Count - this.historyIndex - 1);
        this.history.Add(new HistoryEntry(target, caption) { Selected = this.Transactions.IsVisible ? this.Transactions.SelectedRow : null });
        if (this.history.Count > MaxHistory)
        {
            this.history.RemoveAt(0);
        }
        this.historyIndex = this.history.Count - 1;
        this.UpdateNavigationButtons();
    }

    /// <summary>Whether Back has somewhere to go: the view before, or the current entry when something else (a report) replaced it.</summary>
    private bool CanGoBack => this.historyIndex > 0 || (this.historyIndex == 0 && !Equals(this.ShownTarget(), this.history[0].Target));

    private bool CanGoForward => this.historyIndex < this.history.Count - 1;

    /// <summary>Back (Alt+Left, the mouse's back button).</summary>
    internal void GoBack()
    {
        if (!this.CanGoBack)
        {
            return;
        }
        if (Equals(this.ShownTarget(), this.history[this.historyIndex].Target))
        {
            this.historyIndex--;
        }
        this.Restore(this.history[this.historyIndex]);
    }

    /// <summary>Forward (Alt+Right, the mouse's forward button).</summary>
    internal void GoForward()
    {
        if (this.CanGoForward)
        {
            this.historyIndex++;
            this.Restore(this.history[this.historyIndex]);
        }
    }

    private void Restore(HistoryEntry entry)
    {
        this.restoringHistory = true;
        try
        {
            switch (entry.Target)
            {
                case Account { Type: AccountType.Loan } loan:
                    this.AccountsSection.IsExpanded = true;
                    this.Accounts.SelectedAccount = loan;
                    this.ShowAccount(loan);
                    break;
                case Account or Category or Payee or Security:
                    this.Navigate(entry.Target, entry.Selected);
                    break;
                case IList list:
                    this.ShowTransactions().ShowList(entry.Caption ?? string.Empty, (IList<Transaction>)list);
                    if (entry.Selected != null)
                    {
                        this.Transactions.SelectRow(entry.Selected);
                    }
                    break;
                case Control pane:
                    this.ShowPane(pane);
                    break;
            }
        }
        finally
        {
            this.restoringHistory = false;
        }
        this.UpdateNavigationButtons();
    }

    private void UpdateNavigationButtons()
    {
        this.NavigateBackButton.IsEnabled = this.MenuViewBack.IsEnabled = this.CanGoBack;
        this.NavigateForwardButton.IsEnabled = this.MenuViewForward.IsEnabled = this.CanGoForward;
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) => this.GoBack();

    private void OnForwardClick(object? sender, RoutedEventArgs e) => this.GoForward();

    /// <summary>Alt+Left and Alt+Right as in WPF; Cmd+[ and Cmd+] as on the Mac.</summary>
    private void OnNavigationKeyDown(object? sender, KeyEventArgs e)
    {
        bool back = (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt) || (e.Key == Key.OemOpenBrackets && e.KeyModifiers == KeyModifiers.Meta) || e.Key == Key.BrowserBack;
        bool forward = (e.Key == Key.Right && e.KeyModifiers == KeyModifiers.Alt) || (e.Key == Key.OemCloseBrackets && e.KeyModifiers == KeyModifiers.Meta) || e.Key == Key.BrowserForward;
        if (back && this.CanGoBack)
        {
            this.GoBack();
            e.Handled = true;
        }
        else if (forward && this.CanGoForward)
        {
            this.GoForward();
            e.Handled = true;
        }
    }

    /// <summary>The mouse's back and forward buttons.</summary>
    private void OnNavigationPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        PointerPointProperties buttons = e.GetCurrentPoint(this).Properties;
        if (buttons.IsXButton1Pressed && this.CanGoBack)
        {
            this.GoBack();
            e.Handled = true;
        }
        else if (buttons.IsXButton2Pressed && this.CanGoForward)
        {
            this.GoForward();
            e.Handled = true;
        }
    }
}
