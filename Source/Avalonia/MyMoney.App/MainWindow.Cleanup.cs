using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using Walkabout.Utilities;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace MyMoney.App;

/// <summary>The Edit menu, ported from the WPF main window: Find, and the Cleanup repairs and resets over the whole file.</summary>
public partial class MainWindow
{
    private static Task<MessageBoxResult> Tell(string text, string caption, MessageBoxImage image = MessageBoxImage.Information, string? details = null)
        => MessageDialog.ShowAsync(new MessageRequest(text, caption, details, MessageBoxButton.OK, image));

    /// <summary>Edit > Find: the transactions' quick filter, as in WPF.</summary>
    private void OnFindClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            this.ShowTransactions().FocusQuickFilter();
        }
    }

    private void OnRemoveUnusedSecuritiesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            this.CommitAll();
            int count = this.money.GetUnusedSecurities().Count;
            this.money.RemoveUnusedSecurities();
            this.SecuritiesList.Refresh();
            this.ShowMessage($"Removed {count} unused securities");
        }
    }

    private async void OnCheckTransfersClick(object? sender, RoutedEventArgs e)
    {
        if (!await this.CheckTransfersAsync())
        {
            return;
        }
        this.ShowMessage("No dangling transfers");
    }

    /// <summary>
    /// Finds transfers whose other side is missing (the core also clears transfers to deleted accounts), and offers
    /// to show them. Returns true when there were none or the user declined, as WPF's CheckTransfers does.
    /// </summary>
    internal async Task<bool> CheckTransfersAsync()
    {
        if (this.money == null)
        {
            return true;
        }
        this.CommitAll();
        HashSet<Transaction> dangling = this.money.CheckTransfers();
        if (dangling.Count == 0)
        {
            return true;
        }
        if (await MessageDialog.ShowAsync(new MessageRequest("Dangling transfers have been found, do you want to fix them now?",
                "Dangling Transfers", null, MessageBoxButton.OKCancel, MessageBoxImage.Exclamation)) != MessageBoxResult.OK)
        {
            return true;
        }
        this.Accounts.SelectedAccount = null;
        this.ShowTransactions().ShowList("Dangling transfers", dangling.OrderBy(t => t.Date).ToList());
        return false;
    }

    /// <summary>Gives the Split category back to transactions that have splits but lost it (an old bug), keeping the old one in the memo.</summary>
    private async void OnFixSplitsClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null)
        {
            return;
        }
        this.CommitAll();
        List<Transaction> fixedSplits = [];
        foreach (Transaction t in this.money.Transactions.GetAllTransactions())
        {
            if (t.Category != this.money.Categories.Split && t.IsSplit)
            {
                if (t.Category != null)
                {
                    string separator = !string.IsNullOrEmpty(t.Memo) ? ", " : string.Empty;
                    t.Memo += separator + " Had category " + t.Category.Name;
                }
                t.Category = this.money.Categories.Split;
                fixedSplits.Add(t);
            }
        }
        if (fixedSplits.Count > 0)
        {
            await Tell("Fixed " + fixedSplits.Count + " transactions that still have splits", "Check Splits", MessageBoxImage.Error);
            this.Accounts.SelectedAccount = null;
            this.ShowTransactions().ShowList("Fixed splits", fixedSplits);
        }
        else
        {
            await Tell("Your splits are all good", "Check Splits");
        }
    }

    private async void OnRemoveDuplicateSecuritiesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            this.CommitAll();
            int removed = this.money.RemoveDuplicateSecurities();
            this.SecuritiesList.Refresh();
            await Tell("Removed " + removed + " duplicate securities", "Removed Duplicate Securities");
        }
    }

    private async void OnRemoveDuplicatePayeesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            this.CommitAll();
            int removed = this.money.RemoveDuplicatePayees();
            this.Payees.Refresh();
            await Tell("Removed " + removed + " duplicate payees", "Removed Duplicate Payees");
        }
    }

    private void OnGCCollectClick(object? sender, RoutedEventArgs e) => GC.Collect();

    private async void OnEnvironmentClick(object? sender, RoutedEventArgs e)
    {
        StringBuilder sb = new StringBuilder();
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            sb.AppendLine($"{variable.Key}={variable.Value}");
        }
        await Tell("Click Details to see process environment variables...", "Environment", details: sb.ToString());
    }

    private void OnResetCategoryFrequenciesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            this.money.ResetCategoryFrequencies();
            this.ShowMessage("Reset the frequency of every category");
        }
    }
}
