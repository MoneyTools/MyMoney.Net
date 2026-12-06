using System;
using Walkabout.Data;

namespace MyMoney.App.Reports;

/// <summary>
/// A group of accounts whose cash balances a report drills into (the bank accounts, the credit cards, the cash of the
/// tax-deferred investment accounts...). Ported from the WPF NetWorthReport, where the portfolio report showed it.
/// </summary>
public sealed class AccountGroup
{
    /// <summary>The date of the balances.</summary>
    public DateTime Date { get; set; }

    /// <summary>Which accounts belong to the group.</summary>
    public Predicate<Account> Filter { get; init; } = _ => false;

    /// <summary>What the accounts are ("Bank Account", "Credit Accounts"...), for the heading.</summary>
    public string Title { get; init; } = string.Empty;
}
