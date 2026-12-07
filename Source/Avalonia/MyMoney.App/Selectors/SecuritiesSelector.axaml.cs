using System;
using System.Linq;
using Avalonia.Controls;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>The securities by name, narrowed by the filter (matches symbol or name).</summary>
public partial class SecuritiesSelector : UserControl
{
    private MoneyData? money;

    /// <summary>Creates the selector.</summary>
    public SecuritiesSelector()
    {
        this.InitializeComponent();
    }

    /// <summary>Raised when a security is picked.</summary>
    public event Action<Security>? Selected;

    /// <summary>The selected security, or null.</summary>
    public Security? SelectedSecurity
    {
        get => this.SecurityList.SelectedItem as Security;
        set => this.SecurityList.SelectedItem = value;
    }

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

    /// <summary>Lists the securities again (after one is added or renamed).</summary>
    public void Refresh()
    {
        string filter = this.FilterBox.Text?.Trim() ?? string.Empty;
        bool Matches(string? text) => text != null && text.Contains(filter, StringComparison.CurrentCultureIgnoreCase);
        this.SecurityList.ItemsSource = this.money?.Securities.GetSecuritiesAsList()
            .Where(s => filter.Length == 0 || Matches(s.Symbol) || Matches(s.Name))
            .OrderBy(s => s.Name ?? s.Symbol, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private void OnFilterChanged(object? sender, TextChangedEventArgs e) => this.Refresh();

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.SecurityList.SelectedItem is Security security)
        {
            this.Selected?.Invoke(security);
        }
    }
}
