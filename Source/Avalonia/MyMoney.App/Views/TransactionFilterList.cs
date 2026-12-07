using System.Collections.Generic;
using Walkabout.Data;
using Walkabout.Utilities;

namespace MyMoney.App.Views;

/// <summary>
/// The rows of a view that match a quick filter, with WPF's TransactionCollection matching: any field of the
/// transaction or its splits, the account name in views across accounts, and security, prices and activity in
/// investment views. The filter uses the core's syntax (words, quotes, and/or, not, amounts).
/// </summary>
internal sealed class TransactionFilterList : FilteredObservableCollection<Transaction>
{
    private readonly bool filterOnAccountName;
    private readonly bool filterOnInvestmentInfo;

    public TransactionFilterList(IEnumerable<Transaction> rows, bool filterOnAccountName, bool filterOnInvestmentInfo, string filter)
        : base(rows)
    {
        this.filterOnAccountName = filterOnAccountName;
        this.filterOnInvestmentInfo = filterOnInvestmentInfo;
        this.Filter = filter;
    }

    /// <inheritdoc />
    public override bool IsMatch(Transaction t, FilterLiteral filterToken)
    {
        if (filterToken == null)
        {
            return true;
        }
        return Transactions.IsAnyFieldsMatching(t, filterToken, this.filterOnAccountName) || Transactions.IsSplitsMatching(t.Splits, filterToken) ||
               (this.filterOnInvestmentInfo && t.Investment != null && IsMatch(t.Investment, filterToken));
    }

    private static bool IsMatch(Investment i, FilterLiteral filter) =>
        (i.Security != null && (filter.MatchSubstring(i.Security.Name) || filter.MatchSubstring(i.Security.Symbol))) ||
        filter.MatchDecimal(i.Price) ||
        filter.MatchDecimal(i.UnitPrice) ||
        (i.Type != InvestmentType.None && filter.MatchString(i.Type.ToString()));
}
