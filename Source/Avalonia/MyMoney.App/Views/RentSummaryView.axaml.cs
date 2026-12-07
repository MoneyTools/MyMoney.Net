using System;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Data;

namespace MyMoney.App.Views;

/// <summary>
/// A rental building's income, expenses by kind and profit (split between its owners), for all its years or one year.
/// Ported from the WPF RentSummaryView, with the same totals.
/// </summary>
public partial class RentSummaryView : UserControl
{
    /// <summary>Creates the view.</summary>
    public RentSummaryView()
    {
        this.InitializeComponent();
        this.RentPaymentsButton.IsEnabled = false;
    }

    /// <summary>Raised to list the payments behind the totals: of the building, of the year when not null.</summary>
    public event Action<RentBuilding, int?>? ShowPayments;

    /// <summary>The building shown, or null.</summary>
    public RentBuilding? Building { get; private set; }

    /// <summary>The year shown, or null for all the building's years.</summary>
    public int? Year { get; private set; }

    /// <summary>The period shown: the year, or the range of years ("2024 - 2026").</summary>
    public string Period { get; private set; } = string.Empty;

    /// <summary>The income (positive).</summary>
    public decimal TotalIncomes { get; private set; }

    /// <summary>The taxes (expenses are negative).</summary>
    public decimal TotalExpensesTaxes { get; private set; }

    /// <summary>The repairs.</summary>
    public decimal TotalExpensesRepairs { get; private set; }

    /// <summary>The maintenance.</summary>
    public decimal TotalExpensesMaintenance { get; private set; }

    /// <summary>The management.</summary>
    public decimal TotalExpensesManagement { get; private set; }

    /// <summary>The mortgage interest.</summary>
    public decimal TotalExpensesInterest { get; private set; }

    /// <summary>All the expenses.</summary>
    public decimal TotalExpenses => this.TotalExpensesTaxes + this.TotalExpensesRepairs + this.TotalExpensesMaintenance + this.TotalExpensesManagement + this.TotalExpensesInterest;

    /// <summary>Income plus expenses (which are negative).</summary>
    public decimal TotalProfit => this.TotalIncomes + this.TotalExpenses;

    /// <summary>The first owner's share of the profit.</summary>
    public decimal TotalProfitOwner1 => this.Building == null ? 0 : this.TotalProfit * this.Building.OwnershipPercentage1 / 100;

    /// <summary>The second owner's share of the profit.</summary>
    public decimal TotalProfitOwner2 => this.Building == null ? 0 : this.TotalProfit * this.Building.OwnershipPercentage2 / 100;

    /// <summary>Shows the totals of all the years of <paramref name="building"/>.</summary>
    public void ShowBuilding(RentBuilding building)
    {
        RentExpenseTotal expenses = building.TotalExpense;
        this.Show(building, null, building.Period, building.TotalIncome, expenses);
    }

    /// <summary>Shows the totals of one year of a building.</summary>
    public void ShowYear(RentalBuildingSingleYear year)
    {
        // departments in the core's order: income, taxes, repairs, maintenance, management, interest
        RentExpenseTotal expenses = new RentExpenseTotal
        {
            TotalTaxes = year.Departments[1].Total,
            TotalRepairs = year.Departments[2].Total,
            TotalMaintenance = year.Departments[3].Total,
            TotalManagement = year.Departments[4].Total,
            TotalInterest = year.Departments[5].Total,
        };
        this.Show(year.Building, year.Year, year.Year.ToString(CultureInfo.CurrentCulture), year.TotalIncome, expenses);
    }

    private void Show(RentBuilding building, int? year, string period, decimal income, RentExpenseTotal expenses)
    {
        this.Building = building;
        this.Year = year;
        this.Period = period;
        this.TotalIncomes = income;
        this.TotalExpensesTaxes = expenses.TotalTaxes;
        this.TotalExpensesRepairs = expenses.TotalRepairs;
        this.TotalExpensesMaintenance = expenses.TotalMaintenance;
        this.TotalExpensesManagement = expenses.TotalManagement;
        this.TotalExpensesInterest = expenses.TotalInterest;

        this.RentBuildingText.Text = building.Name;
        this.RentPeriodText.Text = period;
        this.RentIncomeText.Text = Format(this.TotalIncomes);
        this.RentExpenseText.Text = Format(this.TotalExpenses);
        this.RentTaxesText.Text = Format(this.TotalExpensesTaxes);
        this.RentRepairsText.Text = Format(this.TotalExpensesRepairs);
        this.RentMaintenanceText.Text = Format(this.TotalExpensesMaintenance);
        this.RentManagementText.Text = Format(this.TotalExpensesManagement);
        this.RentInterestText.Text = Format(this.TotalExpensesInterest);
        this.RentProfitText.Text = Format(this.TotalProfit);
        this.RentOwner1Text.Text = Owner(building.OwnershipName1, building.OwnershipPercentage1);
        this.RentOwner1ProfitText.Text = Format(this.TotalProfitOwner1);
        this.RentOwner2Text.Text = Owner(building.OwnershipName2, building.OwnershipPercentage2);
        this.RentOwner2ProfitText.Text = Format(this.TotalProfitOwner2);
        // an owner that is not set is not shown (WPF shows " 0%")
        this.RentOwner1Text.IsVisible = this.RentOwner1ProfitText.IsVisible = HasOwner(building.OwnershipName1, building.OwnershipPercentage1);
        this.RentOwner2Text.IsVisible = this.RentOwner2ProfitText.IsVisible = HasOwner(building.OwnershipName2, building.OwnershipPercentage2);
        this.RentPaymentsButton.IsEnabled = true;
    }

    private static bool HasOwner(string? name, decimal percentage) => !string.IsNullOrWhiteSpace(name) || percentage != 0;

    private static string Owner(string? name, decimal percentage) => $"{name} {percentage.ToString(CultureInfo.CurrentCulture)}%";

    private static string Format(decimal amount) => amount.ToString("C", CultureInfo.CurrentCulture);

    private void OnPaymentsClick(object? sender, RoutedEventArgs e)
    {
        if (this.Building is RentBuilding building)
        {
            this.ShowPayments?.Invoke(building, this.Year);
        }
    }
}
