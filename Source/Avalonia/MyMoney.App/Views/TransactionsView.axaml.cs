using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MyMoney.App.Dialogs;
using MyMoney.App.Reports;
using Walkabout.Data;
using Walkabout.StockQuotes;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Views;

/// <summary>
/// The transactions of one account, category, payee or security, editable in a grid.
/// Account views add, edit and delete; the others edit the transactions they list (rows standing for one part of a split
/// are read-only). Every edit goes through the core's own setters.
/// </summary>
public partial class TransactionsView : UserControl
{
    private MoneyData? money;

    /// <summary>Creates the view.</summary>
    public TransactionsView()
    {
        this.InitializeComponent();
    }

    /// <summary>Raised with a message for the status bar (why an edit was refused, for example).</summary>
    public event Action<string>? Message;

    /// <summary>Raised when a security is clicked in the portfolio.</summary>
    public event EventHandler<Security>? SecuritySelected;

    /// <summary>Prices for the portfolio: today's from the securities, past ones from the downloaded quote history.</summary>
    public StockQuoteCache? QuoteCache { get; set; }

    /// <summary>Whether the Portfolio tab of an investment account is showing.</summary>
    public bool ShowingPortfolio => this.AccountTabs.IsVisible && this.AccountTabs.SelectedIndex == 1;

    /// <summary>The open file, or null.</summary>
    public MoneyData? Money
    {
        get => this.money;
        set
        {
            this.money = value;
            this.CategoryNames.Money = value;
            this.Securities.Money = value;
            if (value != null)
            {
                this.SetSuggestions(value);
            }
            this.Clear();
        }
    }

    /// <summary>The account shown, when this is an account view.</summary>
    public Account? Account { get; private set; }

    /// <summary>The category, payee or security shown, when this is not an account view.</summary>
    public object? Subject { get; private set; }

    private CategoryNameConverter CategoryNames => (CategoryNameConverter)this.Resources["CategoryNames"]!;

    private SecurityConverter Securities => (SecurityConverter)this.Resources["Securities"]!;

    /// <summary>Shows nothing.</summary>
    public void Clear()
    {
        this.Account = null;
        this.Subject = null;
        this.CaptionText.Text = string.Empty;
        this.TransactionGrid.ItemsSource = null;
        this.ShowSplits(null);
        this.UpdateButtons();
        this.UpdatePane();
    }

    /// <summary>Shows <paramref name="account"/>'s transactions, selecting <paramref name="select"/> when given.</summary>
    public void ShowAccount(Account account, Transaction? select = null)
    {
        if (this.money == null)
        {
            return;
        }
        this.Account = account;
        this.Subject = null;
        this.CaptionText.Text = account.Name;
        // WPF shows loans in a separate loans view built from categorized payments: view only until it is ported
        bool readOnly = account.Type == AccountType.Loan;
        this.Show(this.money.Transactions.GetTransactionsFrom(account), readOnly, account.IsInvestmentAccount, acrossAccounts: false, select);
        if (readOnly)
        {
            this.Message?.Invoke("Loan accounts are view only: the loans view is not available yet.");
        }
    }

    /// <summary>Shows <paramref name="transactions"/> (from a report, say) under <paramref name="caption"/>.</summary>
    public void ShowList(string caption, IList<Transaction> transactions)
    {
        if (this.money == null)
        {
            return;
        }
        this.Account = null;
        this.Subject = transactions;
        this.CaptionText.Text = caption;
        this.Show(transactions, false, transactions.Any(t => t.Account?.IsInvestmentAccount == true), acrossAccounts: true, null);
    }

    /// <summary>Shows the transactions in <paramref name="category"/> and its subcategories.</summary>
    public void ShowCategory(Category category)
    {
        if (this.money == null)
        {
            return;
        }
        this.Account = null;
        this.Subject = category;
        this.CaptionText.Text = $"Category: {category.Name}";
        this.Show(this.money.Transactions.GetTransactionsByCategory(category, null), false, false, acrossAccounts: true, null);
    }

    /// <summary>Shows the transactions with <paramref name="payee"/>.</summary>
    public void ShowPayee(Payee payee)
    {
        if (this.money == null)
        {
            return;
        }
        this.Account = null;
        this.Subject = payee;
        this.CaptionText.Text = $"Payee: {payee.Name}";
        this.Show(this.money.Transactions.GetTransactionsByPayee(payee, null), false, false, acrossAccounts: true, null);
    }

    /// <summary>Shows the investment transactions in <paramref name="security"/>.</summary>
    public void ShowSecurity(Security security)
    {
        if (this.money == null)
        {
            return;
        }
        this.Account = null;
        this.Subject = security;
        this.CaptionText.Text = $"Security: {security.Name}{(string.IsNullOrEmpty(security.Symbol) ? "" : $" ({security.Symbol})")}";
        this.Show(this.money.Transactions.GetTransactionsBySecurity(security, null), false, true, acrossAccounts: true, null);
    }

    /// <summary>Shows what is shown again, for example after transactions were added elsewhere.</summary>
    public void Refresh()
    {
        switch (this.Subject)
        {
            case Category c:
                this.ShowCategory(c);
                break;
            case Payee p:
                this.ShowPayee(p);
                break;
            case Security s:
                this.ShowSecurity(s);
                break;
            default:
                if (this.Account != null)
                {
                    this.ShowAccount(this.Account, this.TransactionGrid.SelectedItem as Transaction);
                }
                break;
        }
    }

    /// <summary>Commits the cell or row being edited, if any (before saving, for example).</summary>
    public void CommitEdit()
    {
        this.SplitGrid.CommitEdit();
        this.TransactionGrid.CommitEdit();
    }

    private void Show(IList<Transaction> rows, bool readOnly, bool investment, bool acrossAccounts, Transaction? select)
    {
        this.TransactionGrid.CommitEdit();
        this.TransactionGrid.ItemsSource = rows;
        this.TransactionGrid.IsReadOnly = readOnly;
        foreach (DataGridColumn column in this.TransactionGrid.Columns)
        {
            column.IsVisible = (column.Tag as string) switch
            {
                "Investment" => investment,
                "Multi" => acrossAccounts,
                "Single" => !acrossAccounts,
                _ => column.IsVisible,
            };
        }
        if (select != null)
        {
            this.TransactionGrid.SelectedItem = select;
            this.TransactionGrid.ScrollIntoView(select, null);
        }
        this.UpdateButtons();
        this.ShowSplits(this.TransactionGrid.SelectedItem as Transaction);
        this.UpdatePane();
    }

    // ---------------------------------------------------------------- portfolio

    /// <summary>Shows the account's Transactions or Portfolio tab (investment accounts only have tabs).</summary>
    public void SelectTab(bool portfolio)
    {
        this.AccountTabs.SelectedIndex = portfolio ? 1 : 0;
        this.UpdatePane();
    }

    private void OnAccountTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.PortfolioView != null) // null while the markup loads
        {
            this.UpdatePane();
        }
    }

    /// <summary>Shows the transactions or the portfolio, (re)generating the portfolio for the account shown.</summary>
    private void UpdatePane()
    {
        this.AccountTabs.IsVisible = this.Account is { IsInvestmentAccount: true };
        if (this.AccountTabs.SelectedIndex < 0)
        {
            this.AccountTabs.SelectedIndex = 0;
        }
        bool portfolio = this.ShowingPortfolio;
        this.TransactionsPane.IsVisible = !portfolio;
        this.PortfolioView.IsVisible = portfolio;
        this.NewButton.IsVisible = this.SplitButton.IsVisible = this.DeleteButton.IsVisible = !portfolio;
        if (!portfolio)
        {
            return;
        }
        this.TransactionGrid.CommitEdit();
        if (this.PortfolioView.Report is PortfolioReport shown && shown.Account == this.Account && shown.Money == this.money)
        {
            _ = this.PortfolioView.RefreshAsync(); // the transactions may have changed
        }
        else if (this.money != null && this.Account != null)
        {
            PortfolioReport report = new PortfolioReport(this.money, this.QuoteCache ?? new StockQuoteCache(this.money, new DownloadLog()), this.Account);
            report.SecuritySelected += (_, security) => this.SecuritySelected?.Invoke(this, security);
            _ = this.PortfolioView.ShowAsync(report);
        }
    }

    /// <summary>Feeds the Payee, Category and Security cells (of transactions and splits) their suggestions.</summary>
    private void SetSuggestions(MoneyData money)
    {
        // payees, then "Transfer to: <account>" for every open account
        Func<IEnumerable<string>> payees = () => money.Payees.GetPayeesAsList().Select(p => p.Name)
            .Concat(money.Accounts.GetAccounts(true).Select(a => Transaction.GetTransferCaption(a, false)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase);
        Func<IEnumerable<string>> categories = () => money.Categories.GetCategories().Select(c => c.Name);
        // symbols and names: the Security cell accepts either
        Func<IEnumerable<string>> securities = () => money.Securities.GetSecuritiesAsList()
            .SelectMany(s => new[] { s.Symbol, s.Name })
            .Where(text => !string.IsNullOrEmpty(text))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)!;
        foreach (DataGridAutoCompleteColumn column in this.TransactionGrid.Columns.Concat(this.SplitGrid.Columns).OfType<DataGridAutoCompleteColumn>())
        {
            column.Suggestions = (column.Header as string) switch
            {
                "Payee" => payees,
                "Category" => categories,
                "Security" => securities,
                _ => null,
            };
        }
    }

    private void OnTransactionSelected(object? sender, SelectionChangedEventArgs e)
    {
        this.UpdateButtons();
        this.ShowSplits(this.TransactionGrid.SelectedItem as Transaction);
    }

    private void UpdateButtons()
    {
        bool editable = this.money != null && this.Account != null && !this.TransactionGrid.IsReadOnly;
        Transaction? selected = this.TransactionGrid.SelectedItem as Transaction;
        this.NewButton.IsEnabled = editable;
        this.DeleteButton.IsEnabled = editable && selected != null;
        this.SplitButton.IsEnabled = !this.TransactionGrid.IsReadOnly && selected is { IsSplit: false, IsFake: false, IsReadOnly: false };
    }

    // ---------------------------------------------------------------- splits

    /// <summary>Shows the splits of <paramref name="t"/> under the grid when it is split, else hides the panel.</summary>
    private void ShowSplits(Transaction? t)
    {
        if (t == null || !t.IsSplit || t.IsFake)
        {
            this.SplitsPanel.IsVisible = false;
            this.SplitGrid.ItemsSource = null;
            return;
        }
        this.SplitGrid.CommitEdit();
        this.SplitGrid.ItemsSource = t.Splits.GetSplits();
        bool readOnly = this.TransactionGrid.IsReadOnly || t.IsReadOnly;
        this.SplitGrid.IsReadOnly = readOnly;
        this.AddSplitButton.IsEnabled = !readOnly;
        this.DeleteSplitButton.IsEnabled = !readOnly;
        this.RemoveSplitsButton.IsEnabled = !readOnly;
        this.SplitsPanel.IsVisible = true;
        this.UpdateUnassigned(t);
    }

    /// <summary>
    /// The part of the transaction's amount no split accounts for. Computed here rather than by the core's
    /// Splits.Rebalance, which reports a change (marking the file edited) whenever the number moves, even when only viewing.
    /// </summary>
    private static decimal Unassigned(Transaction t) => t.AmountMinusTax - t.Splits.GetSplits().Sum(s => s.Amount);

    private void UpdateUnassigned(Transaction t)
    {
        decimal unassigned = Unassigned(t);
        this.UnassignedText.Text = unassigned == 0 ? "All of the amount is assigned" : $"Unassigned: {unassigned:N2}";
        this.UnassignedText.Foreground = unassigned == 0 ? null : Avalonia.Media.Brushes.OrangeRed;
    }

    private Transaction? SplitOwner => this.SplitGrid.ItemsSource is IList<Split> { Count: > 0 } splits
        ? splits[0].Transaction
        : this.TransactionGrid.SelectedItem as Transaction;

    /// <summary>Turns the selected transaction into a split one, with one split holding its whole amount (as in WPF).</summary>
    private void OnSplitClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.TransactionGrid.SelectedItem is not Transaction t || t.IsSplit || t.IsFake || t.IsReadOnly)
        {
            return;
        }
        this.TransactionGrid.CommitEdit();
        Splits splits = t.NonNullSplits;
        Split first = splits.NewSplit();
        first.Amount = t.Amount;
        first.Category = t.Category;
        splits.AddSplit(first);
        t.Category = this.money.Categories.Split;
        this.UpdateButtons();
        this.ShowSplits(t);
    }

    /// <summary>Adds a split for the unassigned remainder and starts editing its category.</summary>
    private void OnAddSplitClick(object? sender, RoutedEventArgs e)
    {
        if (this.SplitOwner is not Transaction t || !t.IsSplit)
        {
            return;
        }
        this.SplitGrid.CommitEdit();
        Split split = t.Splits.NewSplit();
        split.Amount = Unassigned(t);
        t.Splits.AddSplit(split);
        this.ShowSplits(t);
        this.SplitGrid.SelectedItem = split;
        Dispatcher.UIThread.Post(() =>
        {
            this.SplitGrid.CurrentColumn = this.SplitGrid.Columns.First(c => (string?)c.Header == "Category");
            this.SplitGrid.Focus();
            this.SplitGrid.BeginEdit();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Deletes the selected split; deleting the last one makes the transaction unsplit and uncategorized.</summary>
    private async void OnDeleteSplitClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.SplitGrid.SelectedItem is not Split split || this.SplitOwner is not Transaction t)
        {
            return;
        }
        try
        {
            this.SplitGrid.CancelEdit();
            t.Splits.RemoveSplit(split);
            if (!t.IsSplit)
            {
                t.Category = null;
            }
            await this.money.Rebalance(t);
        }
        catch (Exception ex)
        {
            this.Message?.Invoke(ex.Message);
        }
        this.UpdateButtons();
        this.ShowSplits(t);
    }

    /// <summary>Asks, then removes all splits, leaving the transaction uncategorized.</summary>
    private async void OnRemoveSplitsClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.SplitOwner is not Transaction t || !t.IsSplit)
        {
            return;
        }
        MessageBoxResult answer = await MessageDialog.ShowAsync(new MessageRequest(
            $"Remove the {t.Splits.GetSplits().Count} splits of this transaction?", "Remove splits",
            "The transaction keeps its amount and is left without a category. Transfers made by splits are removed too.",
            MessageBoxButton.YesNo, MessageBoxImage.Question));
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            this.SplitGrid.CancelEdit();
            t.Splits.RemoveAll();
            t.Category = null;
            await this.money.Rebalance(t);
        }
        catch (Exception ex)
        {
            this.Message?.Invoke(ex.Message);
        }
        this.UpdateButtons();
        this.ShowSplits(t);
    }

    /// <summary>Refuses split edits when the transaction is read-only.</summary>
    private void OnSplitBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (this.SplitOwner is { IsReadOnly: true })
        {
            e.Cancel = true;
            this.Message?.Invoke("This transaction is read-only.");
        }
    }

    /// <summary>Updates the unassigned amount, and balances that splits' transfers change.</summary>
    private async void OnSplitRowEditEnded(object? sender, DataGridRowEditEndedEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit && this.money != null && this.SplitOwner is Transaction t)
        {
            this.UpdateUnassigned(t);
            await this.money.Rebalance(t);
        }
    }

    // ---------------------------------------------------------------- editing

    /// <summary>Refuses edits the core does not allow, with a reason in the status bar.</summary>
    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.DataContext is not Transaction t)
        {
            return;
        }
        string? reason = null;
        string column = e.Column.Header as string ?? string.Empty;
        if (t.IsReadOnly || t.IsFake)
        {
            reason = t.IsFake
                ? "This row is one part of a split transaction: edit it from its account."
                : "This transaction is read-only.";
        }
        else if (column == "Amount" && t.Status == TransactionStatus.Reconciled && !t.IsReconciling)
        {
            reason = "The amount of a reconciled transaction can only be changed while balancing the account.";
        }
        else if (column == "Category" && t.IsSplit)
        {
            reason = "This transaction is split: edit its categories in the splits below, or remove the splits.";
        }
        if (reason != null)
        {
            e.Cancel = true;
            this.Message?.Invoke(reason);
        }
    }

    /// <summary>
    /// Writes the edited value to the transaction when a cell is committed (the bindings are Explicit, so typing does
    /// not reach the core), and keeps the cell open if the value is refused, with the reason on the cell or status bar.
    /// </summary>
    private void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
        => ExplicitCommit.OnCellEditEnding(e, this.Message, element => this.OfferToCreate(e.Column.Header as string, element, e.Row.DataContext));

    /// <summary>
    /// When a Category or Security cell names one that does not exist, offers to create it, so the value can then be
    /// committed. Cancelling leaves the name unknown, and the cell refuses it.
    /// </summary>
    private void OfferToCreate(string? column, Control editor, object? row)
    {
        string text = (editor as AutoCompleteBox)?.Text?.Trim() ?? string.Empty;
        if (this.money == null || text.Length == 0)
        {
            return;
        }
        MoneyData money = this.money;
        if (column == "Category" && money.Categories.FindCategory(text) is null or { IsDeleted: true })
        {
            decimal amount = row switch { Transaction t => t.Amount, Split s => s.Amount, _ => 0 };
            Category? created = Modal.Wait(() => NewCategoryDialog.AskAsync(money, text, amount));
            if (created != null && editor is AutoCompleteBox box)
            {
                box.Text = created.Name; // the name as created (trimmed, possibly renamed in the dialog)
            }
        }
        else if (column == "Security" && (money.Securities.FindSymbol(text, false) ?? money.Securities.FindSecurity(text, false)) is null)
        {
            Security? created = Modal.Wait(() => NewSecurityDialog.AskAsync(money, text));
            if (created != null && editor is AutoCompleteBox box)
            {
                box.Text = string.IsNullOrEmpty(created.Symbol) ? created.Name : created.Symbol;
            }
        }
    }

    /// <summary>Recomputes the account's running balance after a row is committed.</summary>
    private async void OnRowEditEnded(object? sender, DataGridRowEditEndedEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit && this.money != null && e.Row.DataContext is Transaction t)
        {
            await this.money.Rebalance(t);
        }
    }

    /// <summary>Delete removes the selected transaction when no cell is being edited.</summary>
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && e.Source is not TextBox && this.DeleteButton.IsEnabled)
        {
            e.Handled = true;
            this.OnDeleteClick(sender, e);
        }
    }

    /// <summary>Adds a transaction dated today to the account and starts editing its payee.</summary>
    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        Account? account = this.Account;
        if (this.money == null || account == null)
        {
            return;
        }
        this.TransactionGrid.CommitEdit();
        Transaction t = this.money.Transactions.NewTransaction(account); // dated now
        this.money.Transactions.AddTransaction(t);
        this.ShowAccount(account, t);
        // start typing the payee once the new row has been laid out
        Dispatcher.UIThread.Post(() =>
        {
            this.TransactionGrid.CurrentColumn = this.TransactionGrid.Columns.First(c => (string?)c.Header == "Payee");
            this.TransactionGrid.Focus();
            this.TransactionGrid.BeginEdit();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Asks, then deletes the selected transaction (and the other side of a transfer).</summary>
    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.TransactionGrid.SelectedItem is not Transaction t)
        {
            return;
        }
        string what = $"{t.Date:d} {t.PayeeOrTransferCaption} {t.Amount:N2}".Trim();
        MessageBoxResult answer = await MessageDialog.ShowAsync(new MessageRequest(
            $"Delete this transaction?\n\n{what}", "Delete transaction",
            t.Transfer != null ? "The matching transaction in the other account is deleted too." : null,
            MessageBoxButton.YesNo, MessageBoxImage.Question));
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            this.TransactionGrid.CancelEdit();
            this.money.RemoveTransaction(t);
            this.Refresh();
        }
        catch (Exception ex)
        {
            // the core refuses, for example, to delete a reconciled transaction
            this.Message?.Invoke(ex.Message);
        }
    }
}
