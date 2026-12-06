using System.Collections.Generic;
using Walkabout.Data;

namespace MyMoney.App;

/// <summary>The values offered by drop-down cells.</summary>
public static class Choices
{
    public static IReadOnlyList<SecurityType> SecurityTypes { get; } =
    [
        SecurityType.None, SecurityType.Bond, SecurityType.MutualFund, SecurityType.Equity, SecurityType.MoneyMarket,
        SecurityType.ETF, SecurityType.Reit, SecurityType.Futures, SecurityType.Private,
    ];

    public static IReadOnlyList<YesNo> YesNo { get; } = [Walkabout.Data.YesNo.Yes, Walkabout.Data.YesNo.No];

    public static IReadOnlyList<AliasType> AliasTypes { get; } = [AliasType.None, AliasType.Regex];
}
