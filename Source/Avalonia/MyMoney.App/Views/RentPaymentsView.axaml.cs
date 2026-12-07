using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Views;

/// <summary>
/// The incomes and expenses of a rental building (all of them, of a year, or of one department in a year) grouped by
/// month with each month's total. WPF lists a department's transactions in its transactions view, and has a (unused)
/// RentPayementsView grouping rent by month; this combines the two, read-only, with a link to each transaction.
/// </summary>
public partial class RentPaymentsView : UserControl
{
    /// <summary>Creates the view.</summary>
    public RentPaymentsView()
    {
        this.InitializeComponent();
    }

    /// <summary>Raised to show the transaction a payment comes from.</summary>
    public event Action<Transaction>? ShowTransaction;

    /// <summary>The open file, or null.</summary>
    public MoneyData? Money { get; set; }

    /// <summary>The payments shown, in date order.</summary>
    public IReadOnlyList<RentPayment> Payments { get; private set; } = [];

    /// <summary>The total of the payments shown.</summary>
    public decimal Total => this.Payments.Sum(p => p.Amount);

    /// <summary>The selected payment, or null.</summary>
    public RentPayment? SelectedPayment
    {
        get => this.RentPaymentGrid.SelectedItem as RentPayment;
        set => this.RentPaymentGrid.SelectedItem = value;
    }

    /// <summary>Shows the payments of one department (a year's income, taxes...) of a building.</summary>
    public void ShowDepartment(RentalBuildingSingleYearSingleDepartment department)
    {
        int index = Array.IndexOf(RentalTotals.Departments.ToArray(), department.Name);
        this.Show(department.Building, department.Year, index < 0 ? null : index);
    }

    /// <summary>
    /// Shows the payments of <paramref name="building"/>: of <paramref name="year"/> only when given, and of the department
    /// at <paramref name="department"/> (an index in <see cref="RentalTotals.Departments"/>) only when given.
    /// </summary>
    public void Show(RentBuilding building, int? year, int? department)
    {
        if (this.Money == null)
        {
            return;
        }
        IReadOnlyList<RentPayment> payments = RentalTotals.Payments(this.Money, building, year, department);
        Dictionary<string, decimal> monthTotals = payments.GroupBy(p => p.Month).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
        this.Payments = payments.Select(p => p with { Group = $"{p.Month}   {monthTotals[p.Month].ToString("C", CultureInfo.CurrentCulture)}" }).ToList();

        DataGridCollectionView view = new DataGridCollectionView(this.Payments);
        view.GroupDescriptions.Add(new DataGridPathGroupDescription(nameof(RentPayment.Group)));
        this.RentPaymentGrid.ItemsSource = view;

        string what = department is int d ? $" {RentalTotals.Departments[d]}" : string.Empty;
        this.RentPaymentsCaption.Text = $"{building.Name} {year?.ToString(CultureInfo.CurrentCulture) ?? building.Period}{what}";
        this.RentPaymentsTotalText.Text = $"{this.Payments.Count} payments, total {this.Total.ToString("C", CultureInfo.CurrentCulture)}";
        this.UpdateButtons();
    }

    private void UpdateButtons() => this.RentTransactionButton.IsEnabled = this.SelectedPayment != null;

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) => this.UpdateButtons();

    private void OnGoToTransactionClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedPayment is RentPayment payment)
        {
            this.ShowTransaction?.Invoke(payment.Transaction);
        }
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e) => this.OnGoToTransactionClick(sender, e);
}
