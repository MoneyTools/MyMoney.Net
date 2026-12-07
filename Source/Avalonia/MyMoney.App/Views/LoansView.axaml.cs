using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MyMoney.App.Charts;
using Avalonia.Threading;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Views;

/// <summary>
/// A loan account: its payments, gathered from the transactions (and splits) in the loan's principal and interest
/// categories plus the payments added by hand, with the interest rate each implies and the balance after each.
/// Ported from the WPF LoansView: editing a payment's principal, interest or rate rebalances it the same way and writes
/// the amounts through to the transaction's splits or the hand-made payment.
/// </summary>
public partial class LoansView : UserControl
{
    private MoneyData? money;
    private Loan? loan;

    // the cell being edited and its value before, to tell what changed (as WPF does)
    private LoanPaymentAggregation? editedPayment;
    private string? editedColumn;
    private decimal valueBefore;
    private bool committed;

    /// <summary>Creates the view.</summary>
    public LoansView()
    {
        this.InitializeComponent();
    }

    /// <summary>Raised with a message for the status bar (the number of payments, why an edit was refused...).</summary>
    public event Action<string>? Message;

    /// <summary>Raised to show the transaction a payment comes from ("Go to transaction", F12).</summary>
    public event Action<Transaction>? ShowTransaction;

    /// <summary>Raised after the loan's properties were changed (its name, categories...), so lists showing it can refresh.</summary>
    public event Action<Account>? AccountChanged;

    /// <summary>The open file, or null.</summary>
    public MoneyData? Money
    {
        get => this.money;
        set
        {
            this.money = value;
            this.Clear();
        }
    }

    /// <summary>The loan account shown, or null.</summary>
    public Account? Account { get; private set; }

    /// <summary>The payments shown, in date order.</summary>
    public IReadOnlyList<LoanPaymentAggregation> Payments => this.loan?.Payments ?? (IReadOnlyList<LoanPaymentAggregation>)[];

    /// <summary>The selected payment, or null.</summary>
    public LoanPaymentAggregation? SelectedPayment
    {
        get => this.LoanGrid.SelectedItem as LoanPaymentAggregation;
        set
        {
            this.LoanGrid.SelectedItem = value;
            if (value != null)
            {
                this.LoanGrid.ScrollIntoView(value, null);
            }
        }
    }

    /// <summary>Shows nothing.</summary>
    public void Clear()
    {
        this.Account = null;
        this.loan = null;
        this.LoanGrid.ItemsSource = null;
        this.UpdateChart();
        this.LoanCaptionText.Text = string.Empty;
        this.LoanHintText.Text = string.Empty;
        this.UpdateButtons();
    }

    /// <summary>Shows the payments of the loan account <paramref name="account"/>.</summary>
    public void ShowAccount(Account account)
    {
        if (this.money == null)
        {
            return;
        }
        this.LoanGrid.CommitEdit();
        this.Account = account;
        // built afresh (WPF caches it from load) so transactions categorized since then are listed; batch mode as in WPF
        account.BatchMode = true;
        try
        {
            this.loan = new Loan(this.money, account);
        }
        finally
        {
            account.BatchMode = false;
        }
        this.LoanGrid.ItemsSource = this.loan.Payments;
        this.UpdateChart();
        this.LoanCaptionText.Text = $"Loan - {account.Name}";
        this.LoanHintText.Text = account.CategoryForPrincipal == null || account.CategoryForInterest == null
            ? "Set the loan's principal and interest categories (Loan properties…) to list the payments made by transactions."
            : $"Payments from transactions in {account.CategoryForPrincipal.GetFullName()} and {account.CategoryForInterest.GetFullName()}, and added by hand. "
              + "Changing a rate (%) recomputes the interest and principal of that payment and of the later ones.";
        this.UpdateButtons();
        this.Message?.Invoke($"{this.loan.Payments.Count} Payments");
    }

    /// <summary>Shows the account's payments again (after its transactions changed elsewhere), keeping the selection's date.</summary>
    public void Refresh()
    {
        if (this.Account is Account account)
        {
            DateTime? selected = this.SelectedPayment?.Date;
            this.ShowAccount(account);
            this.SelectedPayment = this.Payments.FirstOrDefault(p => p.Date == selected);
        }
    }

    /// <summary>Commits the cell being edited, if any (before saving, for example).</summary>
    public void CommitEdit() => this.LoanGrid.CommitEdit();

    private void UpdateButtons()
    {
        LoanPaymentAggregation? selected = this.SelectedPayment;
        this.NewLoanPaymentButton.IsEnabled = this.EditLoanButton.IsEnabled = this.ExportLoanButton.IsEnabled = this.Account != null;
        this.DeleteLoanPaymentButton.IsEnabled = selected?.LoanPayementManualEntry != null;
        this.LoanTransactionButton.IsEnabled = selected?.Transaction != null;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => this.UpdateButtons();

    // ---------------------------------------------------------------- chart and export

    /// <summary>The principal and interest paid in the chart's years, as the totals above the chart show them.</summary>
    public (decimal Principal, decimal Interest) ChartTotals { get; private set; }

    /// <summary>
    /// WPF's LoanChart: the principal and interest paid each year, and their totals. As in WPF, the first
    /// payment is left out: it sets the loan's starting principal.
    /// </summary>
    private void UpdateChart()
    {
        if (this.loan == null || this.loan.Payments.Count == 0)
        {
            this.LoanChart.Data = null;
            this.ChartTotals = (0, 0);
            this.LoanPrincipalTotal.Text = this.LoanInterestTotal.Text = string.Empty;
            return;
        }
        var years = this.loan.Payments.Skip(1)
            .GroupBy(p => p.Date.Year)
            .OrderBy(g => g.Key)
            .Select(g => (Year: g.Key, Principal: g.Sum(p => p.Principal), Interest: g.Sum(p => p.Interest)))
            .ToList();
        ChartDataSeries interest = new ChartDataSeries("Interest");
        ChartDataSeries principal = new ChartDataSeries("Principal");
        foreach (var year in years)
        {
            string label = year.Year.ToString(CultureInfo.InvariantCulture);
            interest.Add(new ChartDataValue(label, -(double)year.Interest, "interest"));
            principal.Add(new ChartDataValue(label, -(double)year.Principal, "principal"));
        }
        ChartData data = new ChartData();
        data.AddSeries(interest);
        data.AddSeries(principal);
        this.LoanChart.Data = data;
        this.LoanChart.ToolTipGenerator = value =>
        {
            StackPanel tip = new StackPanel();
            tip.Children.Add(new TextBlock { Text = value.UserData as string, FontWeight = Avalonia.Media.FontWeight.Bold });
            tip.Children.Add(new TextBlock { Text = value.Label });
            tip.Children.Add(new TextBlock { Text = value.Value.ToString("C0") });
            return tip;
        };
        this.ChartTotals = (Math.Abs(years.Sum(y => y.Principal)), Math.Abs(years.Sum(y => y.Interest)));
        this.LoanPrincipalTotal.Text = this.ChartTotals.Principal.ToString("C");
        this.LoanInterestTotal.Text = this.ChartTotals.Interest.ToString("C");
    }

    /// <summary>Writes the payments as CSV, in the columns WPF's export uses.</summary>
    public void ExportCsv(string path)
    {
        using System.IO.StreamWriter writer = new System.IO.StreamWriter(path, false, System.Text.Encoding.UTF8);
        CsvStore.WriteLoanPaymentHeader(writer);
        foreach (LoanPaymentAggregation payment in this.Payments)
        {
            // the core never sets AccountName (WPF's export leaves the column empty): the payment's account
            if (string.IsNullOrEmpty(payment.AccountName))
            {
                payment.AccountName = payment.Account?.Name;
            }
            CsvStore.WriteLoanPayment(writer, payment);
        }
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        this.LoanGrid.CommitEdit();
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not IStorageProvider storage || this.Account == null)
        {
            return;
        }
        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export loan payments",
            SuggestedFileName = this.Account.Name + ".csv",
            DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType("CSV file") { Patterns = ["*.csv"] }],
        });
        if (file?.TryGetLocalPath() is string path)
        {
            try
            {
                this.ExportCsv(path);
                this.Message?.Invoke($"Exported {this.Payments.Count} payments to {path}");
            }
            catch (Exception ex)
            {
                MessageBoxEx.Show("Error exporting rows\n" + ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    // ---------------------------------------------------------------- editing

    /// <summary>Whether <paramref name="column"/> of <paramref name="payment"/> has somewhere to write the value to.</summary>
    private static bool CanEdit(LoanPaymentAggregation payment, string column)
    {
        bool manual = payment.LoanPayementManualEntry != null;
        return column switch
        {
            "Principal" => manual || payment.SplitForPrincipal != null,
            "Interest" => manual || payment.SplitForInterest != null,
            "%" => manual || payment.SplitForPrincipal != null || payment.SplitForInterest != null,
            "Balance" => false,
            _ => manual, // date, source and payment only belong to a payment added by hand
        };
    }

    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.DataContext is not LoanPaymentAggregation payment || e.Column.Header is not string column)
        {
            return;
        }
        if (!CanEdit(payment, column))
        {
            // WPF lets these be typed in, then loses them (nothing stores them): refuse instead
            e.Cancel = true;
            this.Message?.Invoke(payment.Transaction != null
                ? $"The {column.ToLowerInvariant()} of this payment comes from a transaction: change it there (Go to transaction)."
                : "This value cannot be changed.");
            return;
        }
        this.editedPayment = payment;
        this.editedColumn = column;
        this.valueBefore = column switch
        {
            "Principal" => payment.Principal,
            "Interest" => payment.Interest,
            "%" => payment.Percentage,
            _ => 0,
        };
        this.committed = false;
    }

    private void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        ExplicitCommit.OnCellEditEnding(e, this.Message);
        this.committed = e.EditAction == DataGridEditAction.Commit && !e.Cancel;
    }

    private void OnCellEditEnded(object? sender, DataGridCellEditEndedEventArgs e)
    {
        if (this.committed && this.editedPayment is LoanPaymentAggregation payment && this.editedColumn is string column)
        {
            this.committed = false;
            decimal before = this.valueBefore;
            // after the grid has finished the edit, since rebalancing may reorder the rows
            Dispatcher.UIThread.Post(() => this.Rebalance(payment, column, before));
        }
    }

    /// <summary>
    /// Makes the edited payment consistent, as the WPF view does: a new rate clears the principal and interest of this
    /// payment and of the later transaction payments, which the loan then recomputes from the rate and the balance;
    /// a new principal (or interest) makes the interest (or principal) the rest of the payment. Then the balances are
    /// recomputed, in date order.
    /// </summary>
    private void Rebalance(LoanPaymentAggregation edited, string column, decimal before)
    {
        if (this.loan == null)
        {
            return;
        }
        if (column == "%" && edited.Percentage != before)
        {
            edited.Interest = 0;
            edited.Principal = 0;
            foreach (LoanPaymentAggregation later in this.loan.Payments.Where(p => p.Date >= edited.Date))
            {
                if (later.SplitForInterest != null || later.SplitForPrincipal != null)
                {
                    later.Percentage = edited.Percentage;
                }
                if (later.SplitForInterest != null)
                {
                    later.Interest = 0;
                }
                if (later.SplitForPrincipal != null)
                {
                    later.Principal = 0;
                }
            }
        }
        else if (edited.Payment != 0)
        {
            if (column == "Principal" && edited.Principal != before)
            {
                edited.Interest = edited.Payment - edited.Principal;
            }
            else if (column == "Interest" && edited.Interest != before)
            {
                edited.Principal = edited.Payment - edited.Interest;
            }
        }
        this.SortAndRebalance(edited);
    }

    /// <summary>Keeps the payments in date order (a date may have changed) and recomputes the balances.</summary>
    private void SortAndRebalance(LoanPaymentAggregation? select)
    {
        if (this.loan == null)
        {
            return;
        }
        List<LoanPaymentAggregation> sorted = this.loan.Payments.OrderBy(p => p.Date).ToList();
        if (!sorted.SequenceEqual(this.loan.Payments))
        {
            this.loan.Payments = new ObservableCollection<LoanPaymentAggregation>(sorted);
            this.LoanGrid.ItemsSource = this.loan.Payments;
        }
        this.loan.Rebalance();
        this.UpdateChart();
        if (select != null)
        {
            this.SelectedPayment = select;
        }
        this.UpdateButtons();
    }

    // ---------------------------------------------------------------- commands

    private void OnNewPaymentClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.loan == null || this.Account is not Account account)
        {
            return;
        }
        this.LoanGrid.CommitEdit();
        LoanPaymentAggregation? after = this.SelectedPayment ?? this.loan.Payments.LastOrDefault();
        LoanPayment entry = new LoanPayment { AccountId = account.Id };
        this.money.LoanPayments.Add(entry);
        // the entry first: the payment's setters write through to it
        LoanPaymentAggregation payment = new LoanPaymentAggregation { LoanPayementManualEntry = entry };
        payment.Date = after == null ? DateTime.Today : after.Date.AddMonths(1);
        payment.Account = account;
        this.loan.Payments.Add(payment);
        this.SortAndRebalance(payment);
        this.LoanGrid.CurrentColumn = this.LoanGrid.Columns.First(c => (string?)c.Header == "Payment");
        Dispatcher.UIThread.Post(() => this.LoanGrid.BeginEdit(), DispatcherPriority.Loaded);
    }

    private void OnDeletePaymentClick(object? sender, RoutedEventArgs e) => this.DeleteSelected();

    private void DeleteSelected()
    {
        if (this.money == null || this.loan == null || this.SelectedPayment is not LoanPaymentAggregation payment)
        {
            return;
        }
        if (payment.LoanPayementManualEntry is not LoanPayment entry)
        {
            this.Message?.Invoke("This payment comes from a transaction: delete or recategorize the transaction instead.");
            return;
        }
        this.LoanGrid.CommitEdit();
        if (MessageBoxEx.Show("Are you sure you want to delete?", "Please confirm.", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }
        this.money.LoanPayments.Remove(entry);
        this.loan.Payments.Remove(payment);
        this.SortAndRebalance(null);
    }

    private void OnGoToTransactionClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedPayment?.Transaction is Transaction transaction)
        {
            this.LoanGrid.CommitEdit();
            this.ShowTransaction?.Invoke(transaction);
        }
    }

    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F12)
        {
            this.OnGoToTransactionClick(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && e.Source is not TextBox)
        {
            this.DeleteSelected();
            e.Handled = true;
        }
    }

    private async void OnEditLoanClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.Account is not Account account)
        {
            return;
        }
        this.LoanGrid.CommitEdit();
        if (await LoanDialog.EditAsync(this.money, account))
        {
            // the categories may have changed, and with them the payments
            this.ShowAccount(account);
            this.AccountChanged?.Invoke(account);
        }
    }
}

/// <summary>Dims zero amounts (an opacity of 0.4), as the WPF loans view does.</summary>
public sealed class ZeroToOpacityConverter : IValueConverter
{
    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is decimal d && d == 0 ? 0.4 : 1.0;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
