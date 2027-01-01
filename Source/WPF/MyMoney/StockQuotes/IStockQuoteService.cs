using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Navigation;
using System.Xml;
using System.Xml.Serialization;
using Walkabout.Data;
using Walkabout.Utilities;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace Walkabout.StockQuotes
{

    public class DownloadCompleteEventArgs : EventArgs
    {
        /// <summary>
        /// A status message to display on completion.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Set this to true if the entire download is complete.  Set it to false if
        /// it is just a batch completion.
        /// </summary>
        public bool Complete { get; set; }
    }

    /// <summary>
    /// This exception is raised to signal to that a stock symbol was not found, either it's invalid, or the service does not provide
    /// info on this symbol.
    /// </summary>
    public class StockSymbolNotFoundException : Exception
    {
        public StockSymbolNotFoundException(string symbol, string msg) : base(msg) { this.Symbol = symbol; }
        public string Symbol { get; set; }
    }


    public interface IStockQuoteService
    {
        /// <summary>
        /// Returns the name of the service.
        /// </summary>
        string FriendlyName { get; }

        /// <summary>
        /// Whether this service is configured with an Api Key
        /// </summary>
        bool IsEnabled { get; }

        /// <summary>
        /// Fetch latest security information for the given securities (most recent closing price).
        /// This can be called multiple times so the service needs to keep a queue of pending
        /// downloads.
        /// </summary>
        /// <param name="securities">List of securities to fetch </param>
        void BeginFetchQuotes(List<string> symbols);

        /// <summary>
        /// Test that the given api key works.
        /// </summary>
        /// <param name="apiKey"></param>
        /// <param name="ticker">A ticker symbol to test with</param>
        /// <returns>Error if something goes wrong, or empty string</returns>
        Task<string> TestApiKeyAsync(string apiKey, string ticker);

        /// <summary>
        /// Updates the given StockQuoteHistory with daily quotes back as far as the service provides
        /// or until the stock IPO.  
        /// 
        /// The history of stock quotes must be split adjusted, meaning it is showing what the
        /// effective price of 1 share was, so if you paid $100 for a stock in 2010 and 
        /// there was a 2:1 stock split in 2012, then you really only paid $50 for 1 share
        /// in 2010 because that $100 actually paid for 2. So split adjustment means the
        /// stock quote history for 2010 shows the price was $50. This ensures the entire
        /// history is showing the price for 1 share according to today's share count.
        /// </summary>
        /// <param name="symbol">The stock whose history is to be downloaded</param>
        /// <returns>Returns true if the download was cancelled</returns>
        Task<bool> UpdateHistory(StockQuoteHistory history);

        /// <summary>
        /// Get an updated list of stock splits for the given security starting at the given date.
        /// </summary>
        /// <param name="security">the security to find splits for</param>
        /// <param name="dateFrom">The date to start from</param>
        /// <returns>The existing or updated list of stock splits</returns>
        /// <exception cref="StockSymbolNotFoundException">If there is no online data for this security</exception>
        /// <exception cref="Exception">If something else goes wrong</exception>
        Task<IList<StockSplit>> UpdateStockSplits(Security security, DateTime dateFrom);

        /// <summary>
        /// Return a count of pending downloads.
        /// </summary>
        int PendingCount { get; }

        /// <summary>
        /// For the current session until all downloads are complete this returns the number of
        /// items completed from the batch provided in BeginFetchQuotes.  Once all downloads are
        /// complete this goes back to zero.
        /// </summary>
        int DownloadsCompleted { get; }

        /// <summary>
        /// Each downloaded quote is raised as an event on this interface.  Could be from any thread.
        /// </summary>
        event EventHandler<StockQuote> QuoteAvailable;

        /// <summary>
        /// Event means a given stock quote symbol was not found by the stock quote service.  
        /// </summary>
        event EventHandler<StockSymbolNotFoundException> SymbolNotFound;

        /// <summary>
        /// If some error happens fetching a quote, this event is raised.
        /// </summary>
        event EventHandler<string> DownloadError;

        /// <summary>
        /// If the service is performing a whole batch at once, this event is raised after each batch is complete.
        /// If there are still more downloads pending the boolean value for the Complete property is false.
        /// This is also raised when the entire pending list is completed with the boolean set to true.
        /// </summary>
        event EventHandler<DownloadCompleteEventArgs> Complete;

        /// <summary>
        /// This event is raised if quota limits are stopping the service from responding right now.
        /// The boolean is true when suspended, and false when resuming.
        /// </summary>
        event EventHandler<bool> Suspended;

        /// <summary>
        /// Each downloaded quote is raised as an event on this interface.  Could be from any thread.
        /// </summary>
        event EventHandler<StockQuoteHistory> HistoryAvailable;

        /// <summary>
        /// Returns true if the service is currently suspended (sleeping)
        /// </summary>
        bool IsSuspended { get; }

        /// <summary>
        /// Stop all pending requests.  But allow new requests after this.
        /// </summary>
        void Cancel();
    }

    public class DateRange: EventArgs
    {
        public DateRange()
        { }
            
        public DateRange(DateTime start, DateTime end)
        {
            this.Start = start;
            this.End = end;
        }

        public DateTime Start { get; set;  }

        public DateTime End { get; set;  }
    }

    /// <summary>
    /// This class encapsulates a new stock quote from IStockQuoteService, and is also
    /// designed for XML serialization
    /// </summary>
    public class StockQuote
    {
        public StockQuote() { }
        [XmlAttribute]
        public string Name { get; set; }
        [XmlAttribute]
        public string Symbol { get; set; }
        [XmlAttribute]
        public DateTime Date { get; set; }
        [XmlAttribute]
        public decimal Open { get; set; }
        [XmlAttribute]
        public decimal Close { get; set; }
        [XmlAttribute]
        public decimal High { get; set; }
        [XmlAttribute]
        public decimal Low { get; set; }
        [XmlAttribute]
        public decimal Volume { get; set; }
        [XmlAttribute]
        public DateTime Downloaded { get; set; }
    }

    /// <summary>
    /// A stock quote log designed for XML serialization.
    /// </summary>
    public class StockQuoteHistory
    {
        private UsHolidays holidays = new UsHolidays();

        public StockQuoteHistory() { this.History = new List<StockQuote>(); }

        public string Symbol { get; set; }
        public string Name { get; set; }
        public bool NotFound { get; set; }
        public DateTime LastUpdate { get; set; }
        public DateTime LastStockSplitUpdate { get; set; }
        [XmlIgnore]
        public DateRange LastRangeFetched { get; set; }

        private DateTime? _earliestTime;
        public DateTime? EarliestTime
        {
            get
            {
                if (!_earliestTime.HasValue && this.History != null && this.History.Count > 0)
                {
                    _earliestTime = this.History[0].Date;
                }
                return _earliestTime;
            }
            set
            {
                _earliestTime = value;
            }
        }

        private HashSet<DateRange> _missingRanges;
        private HashSet<DateTime> _skipMissingDates;

        public HashSet<DateRange> MissingRanges
        {
            get { return _missingRanges; }
            set { _missingRanges = value; _skipMissingDates = null; }
        }

        [XmlIgnore]
        private HashSet<DateTime> SkipMissingDates {
            get
            {
                if (_skipMissingDates == null)
                {
                    _skipMissingDates = new HashSet<DateTime>();
                    if (this.MissingRanges != null)
                    {
                        foreach (var range in this.MissingRanges)
                        {
                            for (DateTime d = range.Start; d <= range.End; d = d.AddDays(1))
                            {
                                _skipMissingDates.Add(d);
                            }
                        }
                    }
                }
                return _skipMissingDates;
            }
        }

        /// <summary>
        /// The history of stock quotes, split adjusted, meaning it is showing what the
        /// effective price of 1 share was, so if you paid $100 for a stock in 2010 and 
        /// there was a 2:1 stock split in 2012, then you really only paid $50 for 1 share
        /// in 2010 because that $100 actually paid for 2. So split adjustment means the
        /// stock quote history for 2010 shows the price was $50. This ensures the entire
        /// history is showing the price for 1 share according to today's share count.
        /// </summary>
        public List<StockQuote> History { get; set; }

        public DateTime MostRecentDownload
        {
            get
            {
                if (this.History != null && this.History.Count > 0)
                {
                    return this.History.Last().Downloaded;
                }
                return DateTime.MinValue;
            }
        }

        public bool NeedsUpdating
        {
            get
            {
                if (this.LastUpdate == DateTime.MinValue || this.History.Count == 0)
                {
                    return true;
                }
                var workDay = this.holidays.MostRecentWorkDay;
                var daysBehind = (workDay - this.LastUpdate).TotalDays;
                return daysBehind > 0;
            }
        }

        public bool NeedsUpdatingStockSplits
        {
            get
            {
                if (this.LastStockSplitUpdate == DateTime.MinValue)
                {
                    return true;
                }
                var workDay = this.holidays.MostRecentWorkDay;
                var daysBehind = (workDay - this.LastStockSplitUpdate).TotalDays;
                return daysBehind > 0;
            }
        }

        public List<StockQuote> GetSorted()
        {
            return this.SortByDate(this.History);
        }

        public List<StockQuote> SortByDate(IEnumerable<StockQuote> quotes)
        {
            var result = new SortedDictionary<DateTime, StockQuote>();
            if (quotes != null)
            {
                foreach (var quote in quotes)
                {
                    result[quote.Date] = quote;
                }
            }
            return new List<StockQuote>(result.Values);
        }

        internal void UpdateHistory(List<StockQuote> quotes, DateRange range)
        {
            DateTime start = range.Start;
            int pos = 0;
            quotes = this.SortByDate(quotes);
            foreach (var quote in quotes)
            {
                var date = quote.Date;
                this.MergeQuote(quote, ref pos);
                start = this.GetNextMarketOpenDate(date);
            }
        }

        public bool MergeQuote(StockQuote quote)
        {
            int pos = 0;
            return this.MergeQuote(quote, ref pos);
        }

        public bool MergeQuote(StockQuote quote, ref int start)
        {
            this.LastUpdate = DateTime.Today;
            if (this.History == null)
            {
                this.History = new List<StockQuote>();
            }
            quote.Date = quote.Date.Date;
            if (!string.IsNullOrEmpty(quote.Name))
            {
                this.Name = quote.Name;
                quote.Name = null;
            }
            int len = this.History.Count;
            for (int i = start; i < len; i++)
            {
                var h = this.History[i];
                if (h.Date.Date == quote.Date.Date)
                {
                    // already have this one, so update it!
                    h.Downloaded = quote.Downloaded;
                    h.Open = quote.Open;
                    h.Close = quote.Close;
                    h.High = quote.High;
                    h.Low = quote.Low;
                    h.Volume = quote.Volume;
                    start = i; // optimize next call so we start here.
                    return true;
                }
                if (h.Date > quote.Date)
                {
                    // keep it sorted by date
                    this.History.Insert(i, quote);
                    start = i; // optimize next call so we start here.
                    return true;
                }
            }
            this.History.Add(quote);
            start = len;
            return true;
        }

        public static StockQuoteHistory Load(string logFolder, string symbol)
        {
            var filename = GetFileName(logFolder, symbol);
            if (System.IO.File.Exists(filename))
            {
                XmlSerializer s = new XmlSerializer(typeof(StockQuoteHistory));
                using (XmlReader r = XmlReader.Create(filename))
                {
                    return (StockQuoteHistory)s.Deserialize(r);
                }
            }
            return null;
        }

        public void Save(string logFolder)
        {
            var filename = GetFileName(logFolder, this.Symbol);
            XmlSerializer s = new XmlSerializer(typeof(StockQuoteHistory));
            XmlWriterSettings settings = new XmlWriterSettings();
            settings.Indent = true;
            using (XmlWriter w = XmlWriter.Create(filename, settings))
            {
                s.Serialize(w, this);
            }
        }

        public static string GetFileName(string logFolder, string symbol)
        {
            return System.IO.Path.Combine(logFolder, symbol + ".xml");
        }

        internal void Merge(StockQuoteHistory newHistory)
        {
            int pos = 0;
            foreach (var item in newHistory.History)
            {
                this.MergeQuote(item, ref pos);
            }

            // promote any stock quote names to the root (to save space)
            foreach (var item in this.History)
            {
                if (!string.IsNullOrEmpty(item.Name))
                {
                    this.Name = item.Name;
                    item.Name = null;
                }
            }
        }

        private static readonly HashSet<DateTime> KnownClosures = new HashSet<DateTime>(new DateTime[]
        {
            new DateTime(2018, 12, 5), // honor of President George Bush
            new DateTime(2012, 10, 30), // Hurricane Sandy
            new DateTime(2012, 10, 29), // Hurricane Sandy
            new DateTime(2007, 1, 2), // Honor of President Gerald Ford
            new DateTime(2004, 6, 11), // Honor of President Ronald Reagan
            new DateTime(2001, 9, 14), // 9/11
            new DateTime(2001, 9, 13), // 9/11
            new DateTime(2001, 9, 12), // 9/11
            new DateTime(2001, 9, 11), // 9/11
            new DateTime(1994, 4, 27), // Honor of President Richard Nixon
            new DateTime(1985, 9, 27), // Hurricane Gloria
        });

        internal bool IsMarketOpen(DateTime workDay)
        {
            return this.holidays.IsWorkDay(workDay) && !KnownClosures.Contains(workDay) && !this.SkipMissingDates.Contains(workDay);
        }

        internal DateTime GetPreviousMarketOpenDate(DateTime workDay)
        {
            workDay = this.holidays.GetPreviousWorkDay(workDay);
            while (!this.IsMarketOpen(workDay))
            {
                workDay = this.holidays.GetPreviousWorkDay(workDay);
            }
            return workDay;
        }

        internal DateTime GetNextMarketOpenDate(DateTime workDay)
        {
            workDay = this.holidays.GetNextWorkDay(workDay);
            while (!this.IsMarketOpen(workDay))
            {
                workDay = this.holidays.GetNextWorkDay(workDay);
            }
            return workDay;
        }

        internal void AddMissingDateRange(DateRange range)
        {
            if (!this.EarliestTime.HasValue)
            {                
                this.EarliestTime = range.End;
            }
            else
            {
                if (this.MissingRanges == null)
                {
                    this.MissingRanges = new HashSet<DateRange>();
                }
                this.MissingRanges.Add(range);
            }
        }

        /// <summary>
        /// Return the days that seem to be missing in our data.
        /// </summary>
        /// <param name="yearsToCheck">How far to go back in time to find missing data.</param>
        /// <returns></returns>
        internal IEnumerable<DateRange> GetMissingDataRanges(int yearsToCheck)
        {
            var workDay = this.GetPreviousMarketOpenDate(this.holidays.MostRecentWorkDay);
            DateTime stopDate = workDay.AddYears(-yearsToCheck);
            while (!this.IsMarketOpen(stopDate))
            {
                stopDate = this.holidays.GetNextWorkDay(stopDate);
            }

            if (this.History.Count == 0)
            {
                yield return new DateRange(stopDate, workDay);
            }
            else
            {
                const int MAX_SEPARATE_RANGES = 5;
                List<DateRange> ranges = new List<DateRange>();

                // search from current backwards in time so we get the most relevant quotes first.
                for (int i = this.History.Count - 1; i >= 0; i--)
                {
                    StockQuote quote = this.History[i];
                    DateTime date = quote.Date.Date;
                    if (date > workDay)
                    {
                        continue; // might have duplicates?
                    }
                    if (workDay < stopDate)
                    {
                        break;
                    }
                    if (date < workDay)
                    {
                        var missing = new DateRange(date, workDay);
                        this.AddOrConsolidate(missing, ranges);
                        workDay = date; // we are working backwards so skip the range to the start date.
                    }
                    workDay = this.GetPreviousMarketOpenDate(workDay);
                    if (ranges.Count > MAX_SEPARATE_RANGES)
                    {
                        break;
                    }
                }


                if (workDay > stopDate)
                {
                    // then our data doesn't go back far enough!
                    var missing = new DateRange(stopDate, workDay);
                    this.AddOrConsolidate(missing, ranges);
                }

                if (ranges.Count > MAX_SEPARATE_RANGES)
                {
                    // then it's probably more efficient to just do one big call for the whole history.
                    workDay = ranges[0].End;
                    yield return new DateRange(stopDate, workDay);
                }
                else
                {
                    foreach (var result in ranges)
                    {
                        yield return result;
                    }
                }
            }
        }

        private void AddOrConsolidate(DateRange newRange, List<DateRange> ranges)
        {
            var earliest = this.EarliestTime != null ? this.EarliestTime.Value : DateTime.Today.AddYears(-30);

            // Pin to known earliest data
            if (newRange.Start < earliest)
            {
                newRange.Start = earliest;
            }
            if (newRange.End < earliest)
            {
                newRange.End = earliest;
            }
            if (newRange.End.Date == newRange.Start.Date)
            {
                // empty
                return;
            }

            bool consolidated = false;
            if (ranges.Count > 0)
            {
                var latest = ranges[ranges.Count - 1];
                var gap = latest.Start - newRange.End;
                if (gap.TotalDays < 30)
                {
                    // consolidate
                    latest.Start = newRange.Start;
                    consolidated = true;
                }
            }
            if (!consolidated)
            {
                ranges.Add(newRange);
            }
        }

        internal bool RemoveDuplicates()
        {
            if (this.History != null)
            {
                StockQuote previous = null;
                List<StockQuote> duplicates = new List<StockQuote>();
                for (int i = 0; i < this.History.Count; i++)
                {
                    StockQuote quote = this.History[i];
                    if (quote.Date == DateTime.MinValue)
                    {
                        duplicates.Add(quote);
                    }
                    else if (previous != null)
                    {
                        if (previous.Date.Date == quote.Date.Date)
                        {
                            duplicates.Add(previous);
                        }
                    }
                    previous = quote;
                }
                foreach (StockQuote dup in duplicates)
                {
                    this.History.Remove(dup);
                }
                return duplicates.Count > 0;
            }
            return false;
        }

    }


}
