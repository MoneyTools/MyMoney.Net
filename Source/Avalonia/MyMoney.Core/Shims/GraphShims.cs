using System;
using System.Collections.Generic;

// Types the WPF graph generators (Views/GraphGenerators.cs) take from WPF controls; the generators themselves are linked unchanged.

namespace Walkabout.Views.Controls
{
    /// <summary>One point of a trend graph (as in WPF's TrendGraph.xaml.cs).</summary>
    public class TrendValue
    {
        public DateTime Date { get; set; }
        public decimal Value { get; set; }
        public object UserData { get; set; }
    }

    /// <summary>Generates a trend graph's points on demand (as in WPF's TrendGraph.xaml.cs).</summary>
    public interface IGraphGenerator
    {
        IEnumerable<TrendValue> Generate();
        bool IsFlipped { get; }
    }
}

namespace Walkabout.Views
{
    /// <summary>What a transactions view is showing (as in WPF's TransactionsView.xaml.cs).</summary>
    public enum TransactionViewName
    {
        None,
        Account,
        Transfers,
        ByPayee,
        BySecurity,
        ByCategory,
        ByCategoryCustom,
        ByQuery,
        Rental,
        Portfolio,
        ByRental,
        Custom
    }
}
