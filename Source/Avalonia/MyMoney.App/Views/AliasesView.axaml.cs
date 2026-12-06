using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Views;

/// <summary>View > Aliases: patterns that rename downloaded payees to one of the file's payees.</summary>
public partial class AliasesView : UserControl
{
    private MoneyData? money;
    private Alias? created; // stays listed whatever the filter, so it can be filled in

    public AliasesView()
    {
        this.InitializeComponent();
        this.AliasGrid.Columns.OfType<DataGridAutoCompleteColumn>().Single().Suggestions =
            () => this.money?.Payees.GetPayeesAsList().Select(p => p.Name).Order(StringComparer.CurrentCultureIgnoreCase) ?? Enumerable.Empty<string>();
    }

    /// <summary>Raised with a message for the status bar.</summary>
    public event Action<string>? Message;

    /// <summary>The open file, or null.</summary>
    public MoneyData? Money
    {
        get => this.money;
        set
        {
            this.money = value;
            ((PayeeNameConverter)this.Resources["PayeeNames"]!).Money = value;
            this.created = null;
            this.Refresh();
        }
    }

    /// <summary>The aliases listed.</summary>
    public IReadOnlyList<Alias> Aliases => this.AliasGrid.ItemsSource as IReadOnlyList<Alias> ?? [];

    /// <summary>Commits any cell being edited.</summary>
    public void CommitEdit() => this.AliasGrid.CommitEdit();

    /// <summary>Lists the aliases again (matching the filter on pattern or payee), keeping the selection.</summary>
    public void Refresh()
    {
        object? selected = this.AliasGrid.SelectedItem;
        string filter = this.AliasFilterBox.Text?.Trim() ?? string.Empty;
        List<Alias>? list = this.money?.Aliases.GetAliases()
            .Where(a => !a.IsDeleted)
            .Where(a => a == this.created || filter.Length == 0
                || a.Pattern?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) == true
                || a.Payee?.Name?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) == true)
            .OrderBy(a => a.Payee?.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Pattern, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        this.AliasGrid.ItemsSource = list;
        this.AliasGrid.SelectedItem = selected;
    }

    private void OnFilterChanged(object? sender, TextChangedEventArgs e) => this.Refresh();

    private void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e) => ExplicitCommit.OnCellEditEnding(e, this.Message);

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null)
        {
            return;
        }
        this.CommitEdit();
        Alias alias = new Alias { Pattern = "New pattern", AliasType = AliasType.None };
        this.money.Aliases.AddAlias(alias);
        this.created = alias;
        this.Refresh();
        this.AliasGrid.SelectedItem = alias;
        this.AliasGrid.ScrollIntoView(alias, null);
        this.AliasGrid.CurrentColumn = this.AliasGrid.Columns[0];
        Dispatcher.UIThread.Post(() => this.AliasGrid.BeginEdit(), DispatcherPriority.Loaded);
    }

    private void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.AliasGrid.SelectedItem is not Alias alias)
        {
            return;
        }
        this.CommitEdit();
        if (MessageBoxEx.Show($"Delete the alias '{alias.Pattern}'?", "Delete alias", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            this.money.Aliases.RemoveAlias(alias);
            this.Refresh();
        }
    }
}
