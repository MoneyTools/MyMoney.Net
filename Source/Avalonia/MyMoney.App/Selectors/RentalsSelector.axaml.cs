using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MyMoney.App.Dialogs;
using MyMoney.App.Views;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>
/// The rental buildings as a tree: each building with its profit, its years (profit = income + expenses) and each
/// year's departments (income, taxes, repairs, maintenance, management, interest). Ported from the WPF RentsControl,
/// with its context menu (properties, new rental, refresh, delete) also as buttons.
/// </summary>
public partial class RentalsSelector : UserControl
{
    private MoneyData? money;

    /// <summary>Creates the selector.</summary>
    public RentalsSelector()
    {
        this.InitializeComponent();
    }

    /// <summary>
    /// Raised when an item is picked: a <see cref="RentBuilding"/>, a <see cref="RentalBuildingSingleYear"/> or a
    /// <see cref="RentalBuildingSingleYearSingleDepartment"/>.
    /// </summary>
    public event Action<object>? Selected;

    /// <summary>Raised after a building was added, changed or deleted.</summary>
    public event Action? BuildingsChanged;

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

    /// <summary>The buildings listed, by name.</summary>
    public IReadOnlyList<RentBuilding> Buildings => this.RentalTree.ItemsSource as IReadOnlyList<RentBuilding> ?? [];

    /// <summary>The picked building, year or department, or null.</summary>
    public object? SelectedItem
    {
        get => this.RentalTree.SelectedItem;
        set => this.RentalTree.SelectedItem = value;
    }

    /// <summary>The building of the picked item, or null.</summary>
    public RentBuilding? SelectedBuilding => this.SelectedItem switch
    {
        RentBuilding b => b,
        RentalBuildingSingleYear y => y.Building,
        RentalBuildingSingleYearSingleDepartment d => d.Building,
        _ => null,
    };

    /// <summary>
    /// Recomputes the totals from the transactions and lists the buildings again, picking the same building, year or
    /// department (they are rebuilt with fresh totals).
    /// </summary>
    public void Refresh()
    {
        object? selected = this.SelectedItem;
        if (this.money == null)
        {
            this.RentalTree.ItemsSource = null;
            this.UpdateButtons();
            return;
        }
        IReadOnlyList<RentBuilding> buildings = RentalTotals.Aggregate(this.money);
        this.RentalTree.ItemsSource = buildings;
        this.RentalTree.SelectedItem = Find(buildings, selected);
        this.UpdateButtons();
    }

    /// <summary>The item of <paramref name="buildings"/> standing for <paramref name="old"/> (a building, year or department listed before).</summary>
    private static object? Find(IReadOnlyList<RentBuilding> buildings, object? old)
    {
        switch (old)
        {
            case RentBuilding b:
                return buildings.Contains(b) ? b : null;
            case RentalBuildingSingleYear y when buildings.Contains(y.Building):
                return y.Building.Years.GetValueOrDefault(y.Year);
            case RentalBuildingSingleYearSingleDepartment d when buildings.Contains(d.Building):
                return d.Building.Years.GetValueOrDefault(d.Year)?.Departments.FirstOrDefault(x => x.Name == d.Name);
            default:
                return null;
        }
    }

    private void UpdateButtons()
    {
        this.EditRentalButton.IsEnabled = this.SelectedBuilding != null;
        this.DeleteRentalButton.IsEnabled = this.SelectedItem is RentBuilding;
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        this.UpdateButtons();
        if (this.SelectedItem is object item && e.AddedItems.Count > 0)
        {
            this.Selected?.Invoke(item);
        }
    }

    private async void OnNewRentalClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null)
        {
            return;
        }
        // no categories yet (WPF's "--N/A--"): 0 would be whichever category has id 0
        RentBuilding building = new RentBuilding(this.money.Buildings)
        {
            Name = "New Rental",
            CategoryForIncome = -1,
            CategoryForTaxes = -1,
            CategoryForInterest = -1,
            CategoryForRepairs = -1,
            CategoryForMaintenance = -1,
            CategoryForManagement = -1,
        };
        if (await RentalDialog.EditAsync(this.money, building))
        {
            this.money.Buildings.Add(building);
            this.Refresh();
            this.SelectedItem = building;
            this.BuildingsChanged?.Invoke();
        }
    }

    private async void OnPropertiesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null && this.SelectedBuilding is RentBuilding building && await RentalDialog.EditAsync(this.money, building))
        {
            this.Refresh();
            this.Selected?.Invoke(this.SelectedItem ?? building);
            this.BuildingsChanged?.Invoke();
        }
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (this.SelectedItem is RentBuilding)
        {
            this.OnPropertiesClick(sender, e);
        }
    }

    private void OnRefreshClick(object? sender, RoutedEventArgs e) => this.Refresh();

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        // years and departments are computed from the transactions: only buildings can be deleted
        if (this.money == null || this.SelectedItem is not RentBuilding building)
        {
            return;
        }
        if (MessageBoxEx.Show("Delete " + building.Name, "Rental", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }
        this.money.Buildings.RemoveBuilding(building);
        this.SelectedItem = null;
        this.Refresh();
        this.BuildingsChanged?.Invoke();
    }
}
