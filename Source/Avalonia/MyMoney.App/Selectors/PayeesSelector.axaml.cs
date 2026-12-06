using System;
using System.Linq;
using Avalonia.Controls;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>The payees, alphabetically, narrowed by the filter (matches anywhere in the name).</summary>
public partial class PayeesSelector : UserControl
{
    private MoneyData? money;

    /// <summary>Creates the selector.</summary>
    public PayeesSelector()
    {
        this.InitializeComponent();
    }

    /// <summary>Raised when a payee is picked.</summary>
    public event Action<Payee>? Selected;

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

    /// <summary>Lists the payees again (after one is added or renamed).</summary>
    public void Refresh()
    {
        string filter = this.FilterBox.Text?.Trim() ?? string.Empty;
        this.PayeeList.ItemsSource = this.money?.Payees.GetPayeesAsList()
            .Where(p => filter.Length == 0 || p.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private void OnFilterChanged(object? sender, TextChangedEventArgs e) => this.Refresh();

    /// <summary>Raised to rename a payee.</summary>
    public event Action<Payee>? RenameRequested;

    /// <summary>The selected payee, or null.</summary>
    public Payee? SelectedPayee
    {
        get => this.PayeeList.SelectedItem as Payee;
        set => this.PayeeList.SelectedItem = value;
    }

    private void OnRenameClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (this.SelectedPayee is Payee payee)
        {
            this.RenameRequested?.Invoke(payee);
        }
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.PayeeList.SelectedItem is Payee payee)
        {
            this.Selected?.Invoke(payee);
        }
    }
}
