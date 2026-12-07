using System;
using Walkabout.Data;

namespace MyMoney.App;

/// <summary>Balancing an account against a statement, as WPF's main window does with its BALANCE section.</summary>
public partial class MainWindow
{
    /// <summary>The account being balanced, or null.</summary>
    private Account? balancing;

    /// <summary>Reads the statement index of every account (WPF's statements folder next to the file).</summary>
    private void LoadStatements()
    {
        try
        {
            this.statements?.Load();
        }
        catch (Exception ex)
        {
            this.ShowMessage($"Could not read the statements: {ex.Message}");
        }
    }

    /// <summary>Accounts > Balance account: shows the BALANCE section and the account's transactions to reconcile.</summary>
    internal void BalanceAccount(Account account)
    {
        if (this.money == null || this.statements == null)
        {
            return;
        }
        this.EndBalancing(balanced: false, hasStatement: false); // one account at a time, as in WPF
        this.ShowAccountTransactions(account);
        this.balancing = account;
        this.Transactions.StartReconcile(account);
        this.BalancePanel.StatementDateChanged += this.OnBalanceStatementDateChanged;
        this.BalancePanel.Finished += this.EndBalancing;
        this.BalanceSection.IsVisible = true;
        this.BalanceSection.IsExpanded = true;
        this.BalancePanel.Start(this.money, account, this.statements);
        this.OnBalanceStatementDateChanged();
    }

    private void OnBalanceStatementDateChanged() =>
        this.Transactions.SetReconcileDateRange(this.BalancePanel.SelectedPreviousStatement, this.BalancePanel.StatementDate, this.BalancePanel.IsLatestStatement);

    /// <summary>Hides the BALANCE section and ends reconciling (cancelled unless <paramref name="balanced"/>).</summary>
    private void EndBalancing(bool balanced, bool hasStatement)
    {
        if (this.balancing == null)
        {
            return;
        }
        this.BalancePanel.StatementDateChanged -= this.OnBalanceStatementDateChanged;
        this.BalancePanel.Finished -= this.EndBalancing;
        this.balancing = null;
        this.Transactions.EndReconcile(!balanced, hasStatement);
        this.BalanceSection.IsVisible = false;
        this.AccountsSection.IsExpanded = true;
        if (balanced)
        {
            this.ShowMessage("Balanced");
        }
    }
}
