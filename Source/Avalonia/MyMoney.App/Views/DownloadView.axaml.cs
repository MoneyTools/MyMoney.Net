using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Walkabout.Data;
using Walkabout.Importers;

namespace MyMoney.App.Views;

/// <summary>
/// What an import did: one row per file or account, with the number of transactions added, a message or the error;
/// the WPF app shows the same list in its download tab. Picking an account shows its transactions.
/// </summary>
public partial class DownloadView : UserControl
{
    /// <summary>Creates the view.</summary>
    public DownloadView()
    {
        this.InitializeComponent();
    }

    /// <summary>An entry's message, else its error's (the core often puts the same text in both).</summary>
    public static IValueConverter Details { get; } = new FuncValueConverter<DownloadData, string>(d =>
        d == null ? string.Empty : !string.IsNullOrEmpty(d.Message) ? d.Message : d.Error?.Message ?? string.Empty);

    /// <summary>Whether an entry failed (shown in red).</summary>
    public static IValueConverter IsFailure { get; } = new FuncValueConverter<DownloadData, bool>(d => d != null && (d.IsError || d.Error != null));

    /// <summary>Raised when an entry with an account is picked.</summary>
    public event Action<Account>? ShowAccount;

    /// <summary>The entries shown.</summary>
    public IReadOnlyList<DownloadData> Entries { get; private set; } = [];

    /// <summary>Shows <paramref name="entries"/>, every level expanded.</summary>
    public void Show(IReadOnlyList<DownloadData> entries)
    {
        this.Entries = entries;
        this.DownloadTree.ItemsSource = entries;
        this.DownloadTree.UpdateLayout();
        Expand(this.DownloadTree, entries);
    }

    private static void Expand(ItemsControl parent, IEnumerable<DownloadData> entries)
    {
        foreach (DownloadData entry in entries)
        {
            if (entry.Children.Count > 0 && parent.ContainerFromItem(entry) is TreeViewItem item)
            {
                item.IsExpanded = true;
                item.UpdateLayout();
                Expand(item, entry.Children);
            }
        }
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.DownloadTree.SelectedItem is DownloadData { Account: Account account } && !account.IsDeleted)
        {
            this.ShowAccount?.Invoke(account);
        }
    }
}
