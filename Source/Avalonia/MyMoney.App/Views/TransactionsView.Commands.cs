using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Importers;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace MyMoney.App.Views;

/// <summary>
/// The transactions menu, ported from the WPF TransactionsView commands: accept, void, splits, payee and category
/// commands, move, navigation to related views, and export. Shortcuts are the WPF ones.
/// </summary>
public partial class TransactionsView
{
    private Transaction? SelectedTransaction => this.TransactionGrid.SelectedItem as Transaction;

    private IList<Transaction> Rows => this.TransactionGrid.ItemsSource as IList<Transaction> ?? [];

    /// <summary>The transactions shown (Save As CSV writes them).</summary>
    public IReadOnlyList<Transaction> ShownRows => this.Rows.ToList();

    /// <summary>The selected transaction, when it may be changed here.</summary>
    private Transaction? EditableSelection =>
        !this.TransactionGrid.IsReadOnly && this.SelectedTransaction is { IsReadOnly: false } t ? t : null;

    /// <summary>The transaction a row stands for: a split's row in a category view stands for its transaction.</summary>
    private static Transaction Real(Transaction t) => t.IsFake && t.Related != null ? t.Related : t;

    /// <summary>Enables the menu items for the selected row (WPF's CanExecute).</summary>
    private void UpdateMenu()
    {
        Transaction? t = this.SelectedTransaction;
        Transaction? editable = this.EditableSelection;
        bool hasRows = this.money != null && this.Rows.Count > 0;
        bool canEdit = hasRows && !this.TransactionGrid.IsReadOnly;
        this.AcceptItem.IsEnabled = editable != null;
        this.AcceptAllItem.IsEnabled = canEdit;
        this.VoidItem.IsEnabled = editable is { Status: not TransactionStatus.Reconciled };
        this.SplitsItem.IsEnabled = this.SplitButton.IsEnabled;
        this.RenamePayeeItem.IsEnabled = editable?.Payee != null;
        this.LookupPayeeItem.IsEnabled = t?.Payee != null;
        this.RecategorizeItem.IsEnabled = canEdit;
        this.SetTaxDateItem.IsEnabled = editable is { IsFake: false };
        this.DeleteItem.IsEnabled = this.DeleteButton.IsEnabled;
        this.MoveItem.IsEnabled = editable is { IsFake: false } && this.money?.Accounts.Count > 1;
        this.GotoRelatedItem.IsEnabled = t != null;
        this.GotoStatementItem.IsEnabled = t is { HasStatement: true, ReconciledDate: not null } && this.StatementPath != null;
        this.ByAccountItem.IsEnabled = t?.Account != null && (this.Account != t.Account || t.IsFake);
        this.ByCategoryItem.IsEnabled = t is { IsSplit: false, Category: not null };
        this.ByPayeeItem.IsEnabled = t?.Payee != null;
        this.BySecurityItem.IsEnabled = t?.Investment?.Security != null;
        this.ViewSecurityItem.IsEnabled = t?.Investment?.Security != null;
        this.CategoryPropertiesItem.IsEnabled = t is { Category: not null, Transfer: null, IsSplit: false };
        this.ExportItem.IsEnabled = hasRows;
        this.UpdateSplitMenu();
    }

    private void UpdateSplitMenu()
    {
        Transaction? owner = this.SplitsPanel.IsVisible ? this.SplitOwner : null;
        bool editable = owner != null && !this.SplitGrid.IsReadOnly;
        this.CopySplitsItem.IsEnabled = owner is { IsSplit: true } && owner.Splits.Count > 0;
        this.PasteSplitsItem.IsEnabled = editable;
        this.DeleteSplitItem.IsEnabled = editable && this.SplitGrid.SelectedItem is Split;
        this.SplitGotoRelatedItem.IsEnabled = this.SplitGrid.SelectedItem is Split { Transfer: not null };
    }

    private void OnSplitSelected(object? sender, SelectionChangedEventArgs e) => this.UpdateSplitMenu();

    /// <summary>The WPF shortcuts: Ctrl+Space, F3, F5–F8 and F12, also while a cell is being edited.</summary>
    private void OnShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is Avalonia.Visual source && (source == this.TransactionGrid || this.TransactionGrid.IsVisualAncestorOf(source))
            && this.HandleReconcileKey(e))
        {
            e.Handled = true;
            return;
        }
        MenuItem? item = (e.Key, e.KeyModifiers) switch
        {
            (Key.Space, KeyModifiers.Control) => this.AcceptItem,
            (Key.F3, KeyModifiers.None) => this.LookupPayeeItem,
            (Key.F5, KeyModifiers.None) => this.BySecurityItem,
            (Key.F6, KeyModifiers.None) => this.ByPayeeItem,
            (Key.F7, KeyModifiers.None) => this.ByCategoryItem,
            (Key.F8, KeyModifiers.None) => this.ByAccountItem,
            (Key.F12, KeyModifiers.None) => this.GotoRelatedItem,
            _ => null,
        };
        if (item == null || !this.TransactionsPane.IsVisible)
        {
            return;
        }
        e.Handled = true;
        if (item.IsEnabled)
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        }
    }

    // ---------------------------------------------------------------- accept, void

    private void OnAcceptClick(object? sender, RoutedEventArgs e)
    {
        if (this.EditableSelection is Transaction t)
        {
            t.Unaccepted = !t.Unaccepted;
        }
    }

    private void OnAcceptAllClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.TransactionGrid.IsReadOnly)
        {
            return;
        }
        this.CommitEdit();
        this.money.BeginUpdate(this);
        try
        {
            foreach (Transaction t in this.Rows.Where(t => t.Unaccepted))
            {
                t.Unaccepted = false;
            }
        }
        catch (Exception ex)
        {
            this.Message?.Invoke(ex.Message);
        }
        finally
        {
            this.money.EndUpdate();
        }
    }

    private void OnVoidClick(object? sender, RoutedEventArgs e)
    {
        if (this.EditableSelection is Transaction t && t.Status != TransactionStatus.Reconciled)
        {
            try
            {
                t.Status = t.Status == TransactionStatus.Void ? TransactionStatus.None : TransactionStatus.Void;
            }
            catch (Exception ex)
            {
                this.Message?.Invoke(ex.Message);
            }
            this.UpdateMenu();
        }
    }

    // ---------------------------------------------------------------- payee, category, tax date

    private void OnRenamePayeeClick(object? sender, RoutedEventArgs e)
    {
        this.CommitEdit();
        if (this.EditableSelection?.Payee is Payee payee)
        {
            this.RenamePayeeRequested?.Invoke(payee);
        }
    }

    /// <summary>Searches the web for the payee, as WPF does.</summary>
    private void OnLookupPayeeClick(object? sender, RoutedEventArgs e)
    {
        this.CommitEdit();
        if (this.SelectedTransaction?.Payee is Payee payee)
        {
            InternetExplorer.OpenUrl(IntPtr.Zero, "https://www.bing.com/search?q=" + Uri.EscapeDataString(payee.Name));
        }
    }

    /// <summary>Finds the statement file an account's statement of a date was saved with (the main window sets it).</summary>
    public Func<Account, DateTime, string?>? StatementPath { get; set; }

    /// <summary>Opens the statement the selected transaction was reconciled with (WPF's Go to statement).</summary>
    private void OnGotoStatementClick(object? sender, RoutedEventArgs e)
    {
        this.CommitEdit();
        if (this.SelectedTransaction is { HasStatement: true, ReconciledDate: DateTime date, Account: Account account } &&
            this.StatementPath?.Invoke(account, date) is { Length: > 0 } fileName && File.Exists(fileName))
        {
            InternetExplorer.OpenUrl(IntPtr.Zero, fileName);
        }
    }

    /// <summary>Puts one category on every transaction in the view.</summary>
    private async void OnRecategorizeClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.TransactionGrid.IsReadOnly || this.Rows.Count == 0)
        {
            return;
        }
        this.CommitEdit();
        Category? from = (this.SelectedTransaction ?? this.Rows[0]).Category;
        Category? to = await RecategorizeDialog.PickAsync(this.money, from);
        if (to == null || to == from)
        {
            return;
        }
        List<Transaction> rows = this.Rows.ToList();
        this.money.BeginUpdate(this);
        try
        {
            foreach (Transaction t in rows)
            {
                t.Category = to;
            }
        }
        catch (Exception ex)
        {
            this.Message?.Invoke(ex.Message);
        }
        finally
        {
            this.money.EndUpdate();
        }
        this.Refresh();
    }

    /// <summary>Sets or clears the date a transaction counts in for taxes (kept in its extra record).</summary>
    private async void OnSetTaxDateClick(object? sender, RoutedEventArgs e)
    {
        this.CommitEdit();
        if (this.money == null || this.EditableSelection is not Transaction { IsFake: false } t)
        {
            return;
        }
        TransactionExtra? extra = this.money.TransactionExtras.FindByTransaction(t.Id);
        (bool ok, DateTime? date) = await PickDateDialog.PickAsync("Select Tax Date", "Set the tax date for this transaction:",
            extra?.TaxDate ?? t.Date);
        if (!ok)
        {
            return;
        }
        if (date.HasValue && date.Value.Date != t.Date.Date)
        {
            if (extra == null)
            {
                extra = new TransactionExtra { Transaction = t.Id };
                this.money.TransactionExtras.AddExtra(extra);
                t.Extra = extra;
            }
            extra.TaxDate = date.Value;
        }
        else if (extra != null)
        {
            extra.TaxDate = null;
            if (extra.IsEmpty)
            {
                this.money.TransactionExtras.RemoveExtra(extra);
                t.Extra = null;
            }
        }
    }

    private async void OnCategoryPropertiesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null && this.SelectedTransaction is { Category: Category c, Transfer: null, IsSplit: false })
        {
            if (await CategoryDialog.EditAsync(this.money, c) != null)
            {
                this.CategoriesChanged?.Invoke();
                this.Refresh();
            }
        }
    }

    // ---------------------------------------------------------------- move

    /// <summary>Moves the selected transaction (and its attachments) to another account.</summary>
    private async void OnMoveClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.EditableSelection is not Transaction { IsFake: false } t)
        {
            return;
        }
        this.CommitEdit();
        if (t.Status == TransactionStatus.Reconciled)
        {
            await MessageDialog.ShowAsync(new MessageRequest("Cannot move a reconciled transaction", "Move Not Allowed", null,
                MessageBoxButton.OK, MessageBoxImage.Error));
            return;
        }
        Account? account = await SelectAccountDialog.PickAsync(this.money, null, "Select the account you would like to move this transaction to");
        if (account == null || account == t.Account)
        {
            return;
        }
        Account? old = t.Account;
        try
        {
            if (t.HasAttachment)
            {
                this.Attachments?.MoveAttachments(t, account);
            }
            t.Account = account;
            await this.money.Rebalance(account);
            if (old != null)
            {
                await this.money.Rebalance(old);
            }
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(new MessageRequest(ex.Message, "Move failed", ex.ToString(), MessageBoxButton.OK, MessageBoxImage.Error));
        }
        this.Refresh();
    }

    // ---------------------------------------------------------------- navigation

    /// <summary>Shows <paramref name="target"/> (an account, category, payee or security) selecting <paramref name="select"/>.</summary>
    private void Navigate(object target, Transaction? select)
    {
        this.CommitEdit();
        if (this.NavigateRequested != null)
        {
            this.NavigateRequested(target, select);
            return;
        }
        switch (target)
        {
            case Account a:
                this.ShowAccount(a, select);
                break;
            case Category c:
                this.ShowCategory(c, select);
                break;
            case Payee p:
                this.ShowPayee(p, select);
                break;
            case Security s:
                this.ShowSecurity(s, select);
                break;
        }
    }

    private void OnByAccountClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedTransaction is Transaction t && Real(t) is { Account: Account a } real)
        {
            this.Navigate(a, real);
        }
    }

    private void OnByCategoryClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedTransaction is { IsSplit: false, Category: Category c } t)
        {
            this.Navigate(c, t);
        }
    }

    private void OnByPayeeClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedTransaction is { Payee: Payee p } t)
        {
            this.Navigate(p, t);
        }
    }

    private void OnBySecurityClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedTransaction is { Investment.Security: Security s } t)
        {
            this.Navigate(s, t);
        }
    }

    private void OnViewSecurityClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedTransaction is { Investment.Security: Security s })
        {
            this.CommitEdit();
            this.ViewSecurityRequested?.Invoke(s);
        }
    }

    /// <summary>
    /// F12: the other side of a transfer (of the selected split, when the splits have focus), the transaction a split's
    /// row stands for, or else offers to turn a matching transaction in another account into a transfer.
    /// </summary>
    private async void OnGotoRelatedClick(object? sender, RoutedEventArgs e)
    {
        this.CommitEdit();
        bool fromSplits = sender == this.SplitGotoRelatedItem || this.SplitGrid.IsKeyboardFocusWithin;
        if (fromSplits && this.SplitGrid.SelectedItem is Split split)
        {
            if (split.Transfer?.Transaction is Transaction other)
            {
                this.GotoTransaction(other);
            }
            return;
        }
        if (this.SelectedTransaction is not Transaction t)
        {
            return;
        }
        if (t.Transfer?.Transaction is Transaction u)
        {
            this.GotoTransaction(u);
        }
        else if (t.Related != null)
        {
            this.GotoTransaction(t.Related);
        }
        else if (t.IsSplit)
        {
            if (t.Splits.GetSplits().FirstOrDefault(s => s.Transfer != null)?.Transfer.Transaction is Transaction v)
            {
                this.GotoTransaction(v);
            }
        }
        else
        {
            await this.MatchTransferAsync(t);
        }
    }

    private void GotoTransaction(Transaction t)
    {
        if (t.Account != null)
        {
            this.Navigate(t.Account, t);
        }
    }

    /// <summary>
    /// Looks in other accounts for a transaction of the opposite amount near the date, widening the search on request,
    /// and offers to join a single match into a transfer (WPF's AttemptToMatchAndConvertPossibleTransfer).
    /// </summary>
    private async Task MatchTransferAsync(Transaction t)
    {
        if (this.money == null)
        {
            return;
        }
        int days = Walkabout.Configuration.Settings.TheSettings?.TransferSearchDays ?? 5;
        while (true)
        {
            DateTime min = t.Date.AddDays(-days);
            DateTime max = t.Date.AddDays(days);
            List<Transaction> matches = this.money.Transactions.GetAllTransactionsByDate()
                .Where(u => u.Account != t.Account && u.Transfer == null && u.Date >= min && u.Date <= max &&
                            Math.Abs(t.Amount) == Math.Abs(u.Amount) && Math.Sign(t.Amount) != Math.Sign(u.Amount))
                .ToList();
            switch (matches.Count)
            {
                case 1:
                    Transaction found = matches[0];
                    string message = $"Account:  {found.AccountName}\nDate:  {found.Date:d}\nAmount:  {found.Amount:N2}\n" +
                                     $"Category:  {found.CategoryFullName}\nMemo:  {found.Memo}\n\nMerge into a transfer transaction?";
                    if (await MessageDialog.ShowAsync(new MessageRequest(message, "Found a matching transfer", null,
                            MessageBoxButton.YesNo, MessageBoxImage.Question)) == MessageBoxResult.Yes)
                    {
                        if (t.Amount > 0)
                        {
                            MakeTransfer(found, t); // money came from the other account
                        }
                        else
                        {
                            MakeTransfer(t, found);
                        }
                        this.Refresh();
                    }
                    return;
                case 0:
                    days *= 2;
                    if (await MessageDialog.ShowAsync(new MessageRequest(
                            $"No matching transaction found, would you like to try a wider search with ± {days} days?",
                            "Transfer Search Failed", null, MessageBoxButton.YesNo, MessageBoxImage.Question)) != MessageBoxResult.Yes)
                    {
                        return;
                    }
                    break;
                default:
                    string list = string.Join("\n", matches.Select(m => $"{m.AccountName} {m.Date:d} {m.Amount:N2}"));
                    await MessageDialog.ShowAsync(new MessageRequest(list, $"Found {matches.Count} matching transfers", null,
                        MessageBoxButton.OK, MessageBoxImage.Warning));
                    return;
            }
        }
    }

    /// <summary>Joins two transactions into a transfer, keeping both payees in empty memos as a clue (as WPF does).</summary>
    private static void MakeTransfer(Transaction from, Transaction to)
    {
        string memo = from.PayeeName + ">" + to.PayeeName;
        from.Transfer = new Transfer(0, from, to);
        if (string.IsNullOrEmpty(from.Memo))
        {
            from.Memo = memo;
        }
        to.Transfer = new Transfer(0, to, from);
        if (string.IsNullOrEmpty(to.Memo))
        {
            to.Memo = memo;
        }
        from.OnChanged("PayeeOrTransferCaption");
        from.OnChanged("Memo");
        to.OnChanged("PayeeOrTransferCaption");
        to.OnChanged("Memo");
    }

    // ---------------------------------------------------------------- export

    /// <summary>Exports the rows shown to a CSV file, which then opens (WPF's Exporters).</summary>
    private void OnExportClick(object? sender, RoutedEventArgs e)
    {
        this.CommitEdit();
        new Exporters().ExportPrompt(this.Rows.Cast<object>().ToList());
    }

    // ---------------------------------------------------------------- splits clipboard

    private IClipboard? Clipboard => TopLevel.GetTopLevel(this)?.Clipboard;

    /// <summary>Copies the splits as XML, which Paste All Splits adds to another transaction.</summary>
    private async void OnCopySplitsClick(object? sender, RoutedEventArgs e)
    {
        this.SplitGrid.CommitEdit();
        if (this.SplitOwner is { IsSplit: true } t && this.Clipboard is IClipboard clipboard)
        {
            await clipboard.SetTextAsync(t.Splits.Serialize());
        }
    }

    private async void OnPasteSplitsClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.SplitOwner is not Transaction t || this.Clipboard is not IClipboard clipboard)
        {
            return;
        }
        try
        {
            this.SplitGrid.CommitEdit();
            string? xml = await clipboard.TryGetTextAsync();
            if (string.IsNullOrEmpty(xml))
            {
                return;
            }
            t.NonNullSplits.DeserializeInto(this.money, xml);
            await this.money.Rebalance(t);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(new MessageRequest(ex.Message, "Error pasting splits", null, MessageBoxButton.OK, MessageBoxImage.Error));
        }
        this.UpdateButtons();
        this.ShowSplits(t);
    }
}
