using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Walkabout.Data;

namespace MyMoney.App.Views;

/// <summary>WPF's view filters (All, Unreconciled, Uncategorized…).</summary>
public enum TransactionViewFilter
{
    All,
    Reconciled,
    Unreconciled,
    Accepted,
    Unaccepted,
    Categorized,
    Uncategorized,
}

/// <summary>
/// The view filter and balancing (reconcile) mode, ported from the WPF TransactionsView and TransactionSelectors:
/// while balancing, the account's unreconciled transactions are shown with those of the statement being balanced, and
/// Space or a click on the status toggles a transaction's reconciled state for that statement.
/// </summary>
public partial class TransactionsView
{
    private Dictionary<Transaction, TransactionStatus>? reconcilingTransactions;
    private DateTime? reconcileBegin;
    private DateTime? reconcileEnd;
    private TransactionViewFilter filterBeforeReconcile;

    /// <summary>The view filter: which of the transactions are shown.</summary>
    public TransactionViewFilter ViewFilter
    {
        get => this.ViewFilterCombo.SelectedItem is TransactionViewFilter f ? f : TransactionViewFilter.All;
        set => this.ViewFilterCombo.SelectedItem = value;
    }

    /// <summary>Whether an account is being balanced.</summary>
    public bool IsReconciling => this.reconcilingTransactions != null;

    private void InitializeViewFilter()
    {
        this.ViewFilterCombo.ItemsSource = Enum.GetValues<TransactionViewFilter>();
        this.ViewFilterCombo.SelectedItem = TransactionViewFilter.All;
        this.ViewFilterCombo.SelectionChanged += (_, _) => this.OnQuickFilterChanged();
        this.TransactionGrid.CellPointerPressed += this.OnCellPointerPressed;
    }

    /// <summary>The rows the view filter keeps (WPF's GetTransactionIncludePredicate).</summary>
    private IList<Transaction> ApplyViewFilter(IList<Transaction> rows)
    {
        bool reconciling = this.IsReconciling;
        DateTime? begin = this.reconcileBegin;
        bool InStatement(Transaction t) => !begin.HasValue || t.Date >= begin.Value;
        Func<Transaction, bool>? keep = this.ViewFilter switch
        {
            TransactionViewFilter.Accepted => t => !t.Unaccepted,
            TransactionViewFilter.Unaccepted => t => t.Unaccepted,
            TransactionViewFilter.Reconciled => reconciling
                ? t => t.Status == TransactionStatus.Reconciled || t.IsReconciling || InStatement(t)
                : t => t.Status == TransactionStatus.Reconciled,
            TransactionViewFilter.Unreconciled => reconciling
                ? t => (t.Status != TransactionStatus.Reconciled && t.Status != TransactionStatus.Void) || t.IsReconciling || InStatement(t)
                : t => t.Status != TransactionStatus.Reconciled && t.Status != TransactionStatus.Void,
            TransactionViewFilter.Categorized => t => t.Status != TransactionStatus.Void && !t.IsFakeSplit &&
                (t.IsSplit ? t.Splits.Unassigned == 0 : t.Category != null),
            TransactionViewFilter.Uncategorized => t => t.Status != TransactionStatus.Void && !t.IsFakeSplit &&
                (t.IsSplit ? t.Splits.Unassigned > 0 : t.Category == null),
            _ => null,
        };
        if (this.DateRange is var (start, end))
        {
            Func<Transaction, bool>? byState = keep;
            keep = t => t.Date >= start && t.Date < end && (byState == null || byState(t));
        }
        rows = keep == null ? rows : rows.Where(keep).ToList();
        return this.ApplyCategoryFilter(rows);
    }

    // ---------------------------------------------------------------- category filter

    /// <summary>The category picked in the Incomes or Expenses chart (WPF's AddCategoryFilter); Category is null for Unassigned.</summary>
    public (Category? Category, string Name)? CategoryFilter { get; private set; }

    /// <summary>Shows only the rows in <paramref name="category"/> or its subcategories (a split's parts in it as rows of their own); null shows those with no category.</summary>
    public void SetCategoryFilter(Category? category, string name)
    {
        this.CategoryFilter = (category, name);
        this.UpdateCategoryFilterButton();
        this.ShowAgain();
    }

    /// <summary>Shows every category again.</summary>
    public void ClearCategoryFilter()
    {
        if (this.CategoryFilter != null)
        {
            this.CategoryFilter = null;
            this.UpdateCategoryFilterButton();
            this.ShowAgain();
        }
    }

    private void OnClearCategoryFilterClick(object? sender, RoutedEventArgs e) => this.ClearCategoryFilter();

    private void UpdateCategoryFilterButton()
    {
        this.CategoryFilterButton.IsVisible = this.CategoryFilter != null;
        this.CategoryFilterButton.Content = this.CategoryFilter is var (_, name) ? $"{name}  ✕" : null;
    }

    /// <summary>WPF's TransactionCategorySelector over the rows shown.</summary>
    private IList<Transaction> ApplyCategoryFilter(IList<Transaction> rows)
    {
        if (this.CategoryFilter is not var (category, _))
        {
            return rows;
        }
        if (category == null)
        {
            return rows.Where(t => t.Category == null && !t.IsSplit && t.Transfer == null).ToList();
        }
        Predicate<Category> matches = category.Contains;
        List<Transaction> result = [];
        foreach (Transaction t in rows)
        {
            if (t.CategoryMatches(matches))
            {
                result.Add(t);
            }
            else if (t.IsSplit)
            {
                // a read-only row standing for each split part in the category
                result.AddRange(t.SplitsMatchingCategory(matches).Select(split => new Transaction(t, split)));
            }
        }
        return result;
    }

    // ---------------------------------------------------------------- history filter

    /// <summary>The period the History chart picked (start inclusive, end exclusive): only its rows show. Null shows every date.</summary>
    public (DateTime Start, DateTime End)? DateRange { get; private set; }

    /// <summary>Shows only the rows from <paramref name="start"/> up to <paramref name="end"/> (WPF's AddHistoryFilter, which clears the quick filter too).</summary>
    public void SetDateRange(DateTime start, DateTime end)
    {
        this.DateRange = (start, end);
        this.UpdateDateRangeButton();
        if (this.QuickFilter.Length > 0)
        {
            this.QuickFilter = string.Empty; // shows the rows again
        }
        else
        {
            this.ShowAgain();
        }
    }

    /// <summary>Shows every date again.</summary>
    public void ClearDateRange()
    {
        if (this.DateRange != null)
        {
            this.DateRange = null;
            this.UpdateDateRangeButton();
            this.ShowAgain();
        }
    }

    private void OnClearDateRangeClick(object? sender, RoutedEventArgs e) => this.ClearDateRange();

    private void UpdateDateRangeButton()
    {
        this.DateRangeButton.IsVisible = this.DateRange != null;
        if (this.DateRange is var (start, end))
        {
            DateTime last = end.AddDays(-1);
            string text = start.Day == 1 && start.Month == 1 && end == start.AddYears(1) ? start.Year.ToString(CultureInfo.CurrentCulture)
                : start.Day == 1 && end == start.AddMonths(1) ? start.ToString("MMMM yyyy", CultureInfo.CurrentCulture)
                : end == start.AddDays(1) ? start.ToShortDateString()
                : $"{start.ToShortDateString()} – {last.ToShortDateString()}";
            this.DateRangeButton.Content = $"{text}  ✕";
        }
    }

    /// <summary>The account, category... shown changes: a period or category picked for the one before no longer applies.</summary>
    private void ClearDateRangeFor(Account? account, object? subject)
    {
        if (account != this.Account || !Equals(subject, this.Subject))
        {
            this.DateRange = null;
            this.UpdateDateRangeButton();
            this.CategoryFilter = null;
            this.UpdateCategoryFilterButton();
        }
    }

    // ---------------------------------------------------------------- balancing

    /// <summary>Starts balancing <paramref name="account"/> (the balance panel then sets the statement's dates).</summary>
    public void StartReconcile(Account account)
    {
        this.CommitEdit();
        this.filterBeforeReconcile = this.ViewFilter;
        this.reconcilingTransactions = [];
        this.ShowAccount(account);
    }

    /// <summary>
    /// Shows the transactions for the statement from <paramref name="begin"/> (the previous statement) to
    /// <paramref name="end"/>: the unreconciled ones, and those reconciled on <paramref name="end"/>, marked as being reconciled.
    /// </summary>
    public void SetReconcileDateRange(DateTime begin, DateTime end, bool isLatest)
    {
        if (!this.IsReconciling || (begin == DateTime.MinValue && end == DateTime.MinValue))
        {
            return;
        }
        this.reconcileBegin = begin;
        this.reconcileEnd = end;
        this.ShowReconciledState(end);
        if (this.Account != null)
        {
            this.ViewFilter = TransactionViewFilter.Unreconciled; // shows the account again, through the filter
            this.ShowAccount(this.Account, this.reconcilingTransactions!.Keys.OrderBy(t => t.Date).FirstOrDefault());
        }
    }

    /// <summary>Ends balancing: cancelled puts every status back; otherwise the transactions stay reconciled.</summary>
    public void EndReconcile(bool cancelled, bool hasStatement)
    {
        if (this.reconcilingTransactions == null || this.money == null)
        {
            return;
        }
        this.CommitEdit();
        this.SetReconciledState(cancelled);
        if (!cancelled)
        {
            this.money.Transactions.BeginUpdate(false);
            try
            {
                foreach (Transaction t in this.reconcilingTransactions.Keys)
                {
                    t.HasStatement = hasStatement;
                }
            }
            finally
            {
                this.money.Transactions.EndUpdate();
            }
        }
        this.reconcilingTransactions = null;
        this.reconcileBegin = null;
        this.reconcileEnd = null;
        this.ViewFilter = this.filterBeforeReconcile;
        this.Refresh();
    }

    /// <summary>Clears the reconciling marks; <paramref name="cancelled"/> also restores the statuses they replaced.</summary>
    private void SetReconciledState(bool cancelled)
    {
        if (this.money == null || this.reconcilingTransactions == null)
        {
            return;
        }
        this.money.Transactions.BeginUpdate(false);
        try
        {
            foreach ((Transaction t, TransactionStatus before) in this.reconcilingTransactions)
            {
                t.IsReconciling = false;
                if (cancelled)
                {
                    t.Status = before;
                    if (t.Status != TransactionStatus.Reconciled)
                    {
                        t.ReconciledDate = null;
                    }
                }
            }
        }
        finally
        {
            this.money.Transactions.EndUpdate();
        }
        this.RefreshRowClasses();
    }

    /// <summary>Marks the transactions already reconciled on <paramref name="statementDate"/> as being reconciled.</summary>
    private void ShowReconciledState(DateTime statementDate)
    {
        if (this.money == null || this.Account == null)
        {
            return;
        }
        this.SetReconciledState(true);
        this.reconcilingTransactions = [];
        this.money.Transactions.BeginUpdate(false);
        try
        {
            foreach (Transaction t in this.money.Transactions.GetTransactionsFrom(this.Account))
            {
                if (t.ReconciledDate is DateTime date && t.Status == TransactionStatus.Reconciled && date.Date == statementDate.Date)
                {
                    t.IsReconciling = true;
                    this.reconcilingTransactions[t] = t.Status;
                }
            }
        }
        finally
        {
            this.money.Transactions.EndUpdate();
        }
        this.RefreshRowClasses();
    }

    /// <summary>
    /// Space, or a click on the status: while balancing, reconciles the transaction for this statement or puts it back;
    /// otherwise toggles Cleared (WPF's ToggleTransactionStateReconciled).
    /// </summary>
    public void ToggleReconciled(Transaction? t)
    {
        if (t == null || t.Parent == null || t.IsReadOnly)
        {
            return; // stand-in rows for splits have no parent
        }
        t.Parent.BeginUpdate(true);
        try
        {
            if (this.reconcilingTransactions != null)
            {
                if (t.Status != TransactionStatus.Reconciled)
                {
                    this.reconcilingTransactions[t] = t.Status;
                    t.Status = TransactionStatus.Reconciled;
                    t.IsReconciling = true;
                    t.ReconciledDate = this.reconcileEnd;
                    if (t.Unaccepted && Walkabout.Configuration.Settings.TheSettings?.AcceptReconciled == true)
                    {
                        t.Unaccepted = false;
                    }
                }
                else
                {
                    t.Status = this.reconcilingTransactions.TryGetValue(t, out TransactionStatus before) && before != TransactionStatus.Reconciled
                        ? before
                        : TransactionStatus.Cleared;
                    t.IsReconciling = false;
                    t.ReconciledDate = null;
                }
            }
            else if (t.Status == TransactionStatus.None)
            {
                t.Status = TransactionStatus.Cleared;
            }
            else if (t.Status == TransactionStatus.Cleared)
            {
                t.Status = TransactionStatus.None;
            }
        }
        finally
        {
            t.Parent.EndUpdate();
        }
        this.RefreshRowClasses();
    }

    private void OnCellPointerPressed(object? sender, DataGridCellPointerPressedEventArgs e)
    {
        if (this.IsReconciling && (string?)e.Column.Header == "Status" && e.Row.DataContext is Transaction t)
        {
            this.ToggleReconciled(t);
        }
    }

    /// <summary>Space while balancing (not while editing): toggles the selected transaction and moves to the next.</summary>
    private bool HandleReconcileKey(KeyEventArgs e)
    {
        if (!this.IsReconciling || e.Key != Key.Space || e.KeyModifiers != KeyModifiers.None || e.Source is TextBox)
        {
            return false;
        }
        this.ToggleReconciled(this.SelectedTransaction);
        int next = this.TransactionGrid.SelectedIndex + 1;
        if (next < this.Rows.Count)
        {
            this.TransactionGrid.SelectedIndex = next;
            this.TransactionGrid.ScrollIntoView(this.TransactionGrid.SelectedItem, null);
        }
        return true;
    }
}
