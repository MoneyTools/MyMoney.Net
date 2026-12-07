using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Walkabout.Attachments;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>
/// Balancing an account against a statement, ported from WPF's BalanceControl: the previous statement and its
/// balance, the new statement's date, balance, file and interest, and the balance of what is reconciled so far.
/// Done is enabled when they agree; it saves the statement (in WPF's statements folder) and ends balancing.
/// </summary>
public partial class BalancePanel : UserControl
{
    private const NumberStyles Currency = NumberStyles.Currency | NumberStyles.AllowParentheses | NumberStyles.AllowCurrencySymbol;
    private MoneyData? money;
    private Account? account;
    private StatementManager? statements;
    private StatementItem? statement;
    private Category? interestCategory;
    private Transaction? interestTransaction;
    private bool weAddedInterest;
    private bool initializing;
    private List<string> previousDates = [];
    private decimal yourNewBalance;
    private DateTime? statementFileDate;

    public BalancePanel()
    {
        this.InitializeComponent();
        this.StatementDatePicker.SelectedDateChanged += (_, _) =>
        {
            if (!this.initializing && this.money != null)
            {
                this.UpdateBalances(this.StatementDate);
            }
        };
        this.StatementBalanceBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty && !this.initializing)
            {
                this.SetColor(this.StatementBalanceBox, this.NewBalance);
                this.CheckDone(true);
            }
        };
        this.InterestBox.LostFocus += (_, _) => this.CommitInterest();
        this.InterestBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                this.CommitInterest();
            }
        };
        this.StatementFileBox.LostFocus += (_, _) => this.statementFileDate = this.StatementDate;
        this.PreviousDatesCombo.SelectionChanged += this.OnPreviousDateChanged;
        this.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                this.Finish(cancelled: true);
            }
        };
    }

    /// <summary>Raised when the statement's dates change: the transactions shown follow.</summary>
    public event Action? StatementDateChanged;

    /// <summary>Raised when balancing ends: whether it was done (not cancelled), and whether a statement was saved.</summary>
    public event Action<bool, bool>? Finished;

    /// <summary>The date of the statement before this one (where the transactions shown start).</summary>
    public DateTime SelectedPreviousStatement { get; private set; }

    /// <summary>The date of the statement being balanced.</summary>
    public DateTime StatementDate
    {
        get => this.StatementDatePicker.SelectedDate ?? DateTime.Today;
        set => this.StatementDatePicker.SelectedDate = value;
    }

    /// <summary>Whether the newest statement is being balanced (not an earlier one picked again).</summary>
    public bool IsLatestStatement => (this.PreviousDatesCombo.SelectedItem as string) == this.previousDates.LastOrDefault();

    /// <summary>The statement's balance as typed (0 when it isn't an amount).</summary>
    public decimal NewBalance
    {
        get => decimal.TryParse(this.StatementBalanceBox.Text, Currency, CultureInfo.CurrentCulture, out decimal d) ? d : 0;
        set
        {
            this.StatementBalanceBox.Text = value.ToString("C");
            this.SetColor(this.StatementBalanceBox, value);
        }
    }

    /// <summary>The balance of the transactions reconciled up to the statement.</summary>
    public decimal YourNewBalance
    {
        get => this.yourNewBalance;
        private set
        {
            this.yourNewBalance = value;
            this.CurrentBalanceText.Text = value.ToString("C");
            this.SetColor(this.CurrentBalanceText, value);
            this.CheckDone(true);
        }
    }

    /// <summary>The interest earned this statement, as typed.</summary>
    public decimal InterestEarned
    {
        get => decimal.TryParse(this.InterestBox.Text, Currency, CultureInfo.CurrentCulture, out decimal d) ? d : 0;
        private set
        {
            this.InterestBox.Text = value.ToString("C");
            this.SetColor(this.InterestBox, value);
        }
    }

    /// <summary>Starts balancing <paramref name="a"/> (WPF's Reconcile).</summary>
    public void Start(MoneyData money, Account a, StatementManager statements)
    {
        this.initializing = true;
        this.money = money;
        this.account = a;
        this.statements = statements;
        this.statement = null;
        this.interestTransaction = null;
        this.weAddedInterest = false;
        this.statementFileDate = null;
        this.StatementFileBox.Text = string.Empty;

        DateTime oldestUnreconciled = DateTime.Today;
        HashSet<DateTime> previous = [];
        foreach (Transaction t in money.Transactions.GetTransactionsFrom(a))
        {
            if (t.ReconciledDate.HasValue)
            {
                previous.Add(t.ReconciledDate.Value);
            }
            else if (t.Date < oldestUnreconciled)
            {
                oldestUnreconciled = t.Date;
            }
        }
        if (previous.Count == 0)
        {
            oldestUnreconciled = oldestUnreconciled.AddDays(-1);
            previous.Add(oldestUnreconciled);
        }
        foreach (StatementItem item in statements.GetStatements(a))
        {
            previous.Add(item.Date);
        }
        this.previousDates = previous.OrderBy(d => d).Select(d => d.ToShortDateString()).ToList();
        this.previousDates.Add(string.Empty); // the user must move the selection to pick a previous statement
        this.PreviousDatesCombo.ItemsSource = this.previousDates;
        this.AccountInfo.Text = $"{a.Name} ({a.AccountId})";

        DateTime last = a.LastBalance;
        if (last == DateTime.MinValue)
        {
            this.SelectedPreviousStatement = oldestUnreconciled;
        }
        else if (this.previousDates.Contains(last.ToShortDateString()))
        {
            this.SelectedPreviousStatement = last;
        }
        this.PreviousDatesCombo.SelectedIndex = this.previousDates.Count - 1;
        DateTime next = NextStatementDate(this.SelectedPreviousStatement);
        this.StatementDate = next;

        money.Transactions.Changed -= this.OnTransactionsChanged;
        money.Transactions.Changed += this.OnTransactionsChanged;
        // looked up, not created: WPF's getters create the category, so merely opening balancing marked the file edited
        this.interestCategory = money.Categories.FindCategory(InterestCategoryName(a));
        this.FindInterestTransaction(next);
        this.initializing = false;
        this.UpdateBalances(next);
    }

    /// <summary>The category of interest transactions: WPF's InvestmentInterest for brokerage accounts, InterestEarned otherwise.</summary>
    private static string InterestCategoryName(Account a) => a.Type == AccountType.Brokerage ? "Investments:Interest" : "Savings:Interest";

    /// <summary>A month on; the last day of the next month when the date is a month's last.</summary>
    private static DateTime NextStatementDate(DateTime date) =>
        date.AddDays(1).Month != date.Month ? new DateTime(date.Year, date.Month, 1).AddMonths(2).AddDays(-1) : date.AddMonths(1);

    /// <summary>An unreconciled interest transaction in the month before <paramref name="date"/>, whose amount shows as interest.</summary>
    private void FindInterestTransaction(DateTime date)
    {
        this.interestTransaction = null;
        if (this.interestCategory == null)
        {
            this.InterestEarned = 0;
            return;
        }
        DateTime monthBefore = date.AddDays(-31);
        IList<Transaction> list = this.money!.Transactions.GetTransactionsByCategory(this.interestCategory, null);
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Transaction t = list[i];
            if (t.Account == this.account && t.Category == this.interestCategory && t.Date <= date && t.Date > monthBefore &&
                t.Status != TransactionStatus.Reconciled && t.Status != TransactionStatus.Void)
            {
                this.interestTransaction = t;
                this.InterestEarned = t.Amount;
                return;
            }
        }
        this.InterestEarned = 0;
    }

    private void OnTransactionsChanged(object? sender, ChangeEventArgs e)
    {
        if (this.money == null || this.account == null)
        {
            return;
        }
        try
        {
            this.SetPreviousBalance(this.money.ReconciledBalance(this.account, this.StatementDate));
            this.YourNewBalance = this.money.ReconciledBalance(this.account, NextStatementDate(this.StatementDate));
        }
        catch (Exception)
        {
            // balances are recomputed on the next change
        }
    }

    private void UpdateBalances(DateTime statementDate)
    {
        if (this.money == null || this.account == null || this.statements == null)
        {
            return;
        }
        this.SetPreviousBalance(this.money.ReconciledBalance(this.account, statementDate));
        this.YourNewBalance = this.money.ReconciledBalance(this.account, NextStatementDate(statementDate));
        this.statement = this.statements.GetStatement(this.account, statementDate);
        if (this.statementFileDate is DateTime fileDate && (fileDate.Year != statementDate.Year || fileDate.Month != statementDate.Month))
        {
            this.statementFileDate = null;
        }
        if (!this.statementFileDate.HasValue)
        {
            this.StatementFileBox.Text = this.statements.GetStatementFullPath(this.account, statementDate) ?? string.Empty;
        }
        decimal saved = this.statements.GetStatementBalance(this.account, statementDate);
        this.initializing = true;
        this.NewBalance = saved != 0 ? saved : this.money.EstimatedBalance(this.account, statementDate);
        this.initializing = false;
        this.StatementDateChanged?.Invoke();
        this.CheckDone(false);
    }

    private void SetPreviousBalance(decimal value)
    {
        this.PreviousBalanceText.Text = value.ToString("C");
        this.SetColor(this.PreviousBalanceText, value);
    }

    /// <summary>Enables Done when the reconciled balance matches the statement; offers to flip the sign when only it differs.</summary>
    private void CheckDone(bool celebrate)
    {
        if (this.initializing || this.money == null)
        {
            return;
        }
        decimal statementBalance = this.NewBalance;
        bool flipped = this.YourNewBalance == -statementBalance && statementBalance != 0;
        this.ValueSignButton.IsVisible = flipped;
        ToolTip.SetTip(this.ValueSignButton, flipped
            ? $"Click here to change the sign on your new statement balance to '{-statementBalance}' in order to reconcile this account"
            : null);
        bool balanced = this.YourNewBalance == statementBalance;
        this.BalanceDoneButton.IsEnabled = balanced;
        this.BalanceMessageText.Text = !balanced ? string.Empty
            : celebrate ? "Your account is now balanced, click 'Done' to commit this set of reconciled transactions."
            : "Your account is already balanced.";
        decimal delta = statementBalance - this.YourNewBalance;
        this.DeltaText.Text = delta.ToString("C");
        this.SetColor(this.DeltaText, delta);
    }

    private void SetColor(Control control, decimal value)
    {
        IBrush brush = value >= 0 ? Brushes.ForestGreen : Brushes.IndianRed;
        switch (control)
        {
            case TextBlock text:
                text.Foreground = brush;
                break;
            case TextBox box:
                box.Foreground = brush;
                break;
        }
    }

    /// <summary>Adds, updates or (when it was added here) removes the interest transaction for the amount typed.</summary>
    public void CommitInterest()
    {
        if (this.money == null || this.account == null)
        {
            return;
        }
        decimal value = this.InterestEarned;
        if (this.interestTransaction == null && value != 0)
        {
            this.interestCategory ??= this.account.Type == AccountType.Brokerage
                ? this.money.Categories.InvestmentInterest
                : this.money.Categories.InterestEarned;
            Transaction t = this.money.Transactions.NewTransaction(this.account);
            t.Category = this.interestCategory;
            t.Amount = value;
            t.Payee = this.money.Payees.FindPayee(this.account.Name, true);
            t.Date = this.StatementDate;
            this.money.Transactions.AddTransaction(t);
            this.interestTransaction = t;
            this.weAddedInterest = true;
            _ = this.money.Rebalance(this.account);
        }
        if (this.interestTransaction != null)
        {
            this.interestTransaction.Amount = value;
            if (value == 0 && this.weAddedInterest)
            {
                this.money.Transactions.RemoveTransaction(this.interestTransaction);
                this.interestTransaction = null;
                _ = this.money.Rebalance(this.account);
            }
        }
    }

    private void OnPreviousDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.initializing)
        {
            return;
        }
        foreach (string item in e.AddedItems.OfType<string>())
        {
            if (!string.IsNullOrEmpty(item) && DateTime.TryParse(item, out DateTime date))
            {
                this.SelectedPreviousStatement = date.AddMonths(-1);
                this.statementFileDate = null;
                this.StatementDate = date;
                break;
            }
        }
    }

    private void OnValueSignClick(object? sender, RoutedEventArgs e)
    {
        this.NewBalance = -this.NewBalance;
        this.CheckDone(true);
    }

    private async void OnBrowseStatementClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not TopLevel top)
        {
            return;
        }
        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Statement file",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is string path)
        {
            this.StatementFileBox.Text = path;
            this.statementFileDate = this.StatementDate;
        }
    }

    /// <summary>Done: moves the account's last balance date on, saves the statement and ends balancing.</summary>
    private void OnDoneClick(object? sender, RoutedEventArgs e)
    {
        if (this.account != null && this.StatementDate > this.account.LastBalance)
        {
            this.account.LastBalance = this.StatementDate;
        }
        this.Finish(cancelled: false);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Finish(cancelled: true);

    private void Finish(bool cancelled)
    {
        if (this.money == null || this.account == null || this.statements == null)
        {
            return;
        }
        bool hasStatement = false;
        try
        {
            if (!cancelled)
            {
                string fileName = (this.StatementFileBox.Text ?? string.Empty).Trim('"');
                if (!string.IsNullOrEmpty(fileName) && !File.Exists(fileName))
                {
                    throw new FileNotFoundException("File not found: " + fileName);
                }
                hasStatement = this.statement != null
                    ? this.statements.UpdateStatement(this.account, this.statement, this.StatementDate, fileName, this.YourNewBalance, true)
                    : this.statements.AddStatement(this.account, this.StatementDate, fileName, this.YourNewBalance, true);
            }
        }
        catch (Exception ex)
        {
            Walkabout.Utilities.MessageBoxEx.Show(ex.Message, "Error with Statement file", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            this.StatementFileBox.Focus();
            this.StatementFileBox.SelectAll();
            return;
        }
        this.money.Transactions.Changed -= this.OnTransactionsChanged;
        this.interestTransaction = null;
        this.Finished?.Invoke(!cancelled, hasStatement);
    }
}
