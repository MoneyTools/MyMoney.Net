using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>
/// Renames a payee, or every payee matching a pattern, to another (new or existing) payee, optionally keeping it as an
/// alias so downloads are renamed too. Ported from the WPF RenamePayeeDialog, with the same checks and warnings.
/// </summary>
public partial class RenamePayeeDialog : Window
{
    private readonly MoneyData? money;
    private Payee? result;

    public RenamePayeeDialog()
    {
        this.InitializeComponent();
    }

    private RenamePayeeDialog(MoneyData money, Payee from)
        : this()
    {
        this.money = money;
        this.ToBox.ItemsSource = money.Payees.GetPayeesAsList().Select(p => p.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        this.PatternBox.Text = from.Name;
        this.ToBox.Text = from.Name;
        this.Opened += (_, _) => this.ToBox.Focus();
        this.UpdateState();
    }

    /// <summary>Asks how to rename <paramref name="from"/>; returns the payee its transactions now have, or null if cancelled.</summary>
    public static async Task<Payee?> RenameAsync(MoneyData money, Payee from)
    {
        RenamePayeeDialog dialog = new RenamePayeeDialog(money, from);
        await Modal.ShowAsync(dialog);
        return dialog.result;
    }

    private string Pattern => this.PatternBox.Text?.Trim() ?? string.Empty;

    private string Value => this.ToBox.Text?.Trim() ?? string.Empty;

    private AliasType AliasType => this.RegexBox.IsChecked == true ? AliasType.Regex : AliasType.None;

    private void OnTextChanged(object? sender, TextChangedEventArgs e) => this.UpdateState();

    private void OnCheckChanged(object? sender, RoutedEventArgs e) => this.UpdateState();

    private void UpdateState()
    {
        if (this.money == null)
        {
            return;
        }
        this.OkButton.IsEnabled = this.Pattern.Length > 0 && this.Value.Length > 0;
        // an ongoing rename replaces the aliases it subsumes: list them
        List<string> conflicts = this.AutoBox.IsChecked == true && this.Pattern.Length > 0
            ? this.money.FindSubsumedAliases(new Alias { Pattern = this.Pattern, AliasType = this.AliasType }).Select(a => a.Pattern).ToList()
            : [];
        this.ClashingAliases.ItemsSource = conflicts;
        this.ClashPrompt.IsVisible = this.ClashingAliases.IsVisible = conflicts.Count > 0;
    }

    private void OnCamelCaseClick(object? sender, RoutedEventArgs e) => this.ToBox.Text = (this.PatternBox.Text ?? string.Empty).CamelCase();

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null || this.Pattern.Length == 0 || this.Value.Length == 0)
        {
            return;
        }
        MoneyData money = this.money;
        Payee to = money.Payees.FindPayee(this.Value, true);
        string pattern = this.Pattern;
        if (pattern == to.Name)
        {
            this.result = to; // nothing to rename
            this.Close();
            return;
        }

        bool added = false;
        Alias alias;
        if (this.AutoBox.IsChecked == true)
        {
            alias = money.Aliases.FindAlias(pattern) ?? new Alias { Pattern = pattern };
            added = alias.Id == -1 && alias.Parent == null;
            alias.Payee = to;
            alias.AliasType = this.AliasType;
        }
        else
        {
            // a temporary alias, only to find and rename the matching transactions
            alias = new Alias { Pattern = pattern, AliasType = this.AliasType, Payee = to };
        }

        // enumerated, not copied: the core collection's CopyTo is not implemented
        List<Transaction> transactions = money.Transactions.GetAllTransactions().Select(t => t).ToList();
        if (!money.FindAliasMatches(alias, transactions).Any()
            && MessageBoxEx.Show("No matching transactions found (that don't already have the target Payee), do you want to save it anyway?",
                "Warning", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.Cancel)
        {
            this.PatternBox.Focus();
            this.PatternBox.SelectAll();
            return;
        }

        List<Alias> subsumed = money.FindSubsumedAliases(alias).ToList();
        List<string> otherPayees = subsumed.Where(b => b.Payee != alias.Payee).Select(b => b.Payee.Name).Distinct().Order().ToList();
        if (otherPayees.Count > 0)
        {
            string names = string.Join(", ", otherPayees.Take(10)) + (otherPayees.Count > 10 ? ", ..." : string.Empty);
            if (MessageBoxEx.Show($"There are subsumed Aliases that map to {otherPayees.Count} different Payees: [{names}].  Are you sure you want to continue with this rename?",
                "Warning", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.Cancel)
            {
                this.PatternBox.Focus();
                this.PatternBox.SelectAll();
                return;
            }
        }

        foreach (Alias b in subsumed)
        {
            money.Aliases.RemoveAlias(b);
        }
        if (added)
        {
            money.Aliases.AddAlias(alias);
        }
        // every transaction matching the pattern moves to the new payee; payees left unused are removed by the core
        money.ApplyAlias(alias, transactions);
        this.result = to;
        this.Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
