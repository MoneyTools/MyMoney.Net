using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Walkabout.Data;

namespace Walkabout.StockQuotes
{
    /// <summary>
    /// This class encapsulates the REST API on the https://api.apilayer.net/marketstack/v2/ stock service.
    /// See https://docs.apilayer.com/marketstack/docs/.
    /// </summary>
    internal class MarketStack : ThrottledStockQuoteService
    {
        private static int MaxPageLimit = 1000;
        private static readonly string name = "MarketStack";
        private static readonly string baseAddress = "https://api.apilayer.net/marketstack/v2/";
        private const string stockQuoteUri = "https://api.apilayer.net/marketstack/v2/eod?access_key={0}&symbols={1}&date_from={2}&date_to={3}&limit={4}&offset={5}&sort=ASC&limit=1000";
        private const string stockQuoteLatestUri = "https://api.apilayer.net/marketstack/v2/eod/latest?access_key={0}&symbols={1}&limit=1000&offset=0&sort=ASC";
        private const string stockSplitsUri = "https://api.apilayer.net/marketstack/v2/splits?access_key={0}&symbols={1}&date_from={2}&limit=1000&sort=ASC";
        private bool stockSplitsForbidden; // api key is not sufficient
        private bool stockQuotesForbidden;

        public MarketStack(OnlineServiceSettings settings, string logPath) : base(settings, logPath)
        {
            settings.SplitHistoryEnabled = true;
            settings.QuoteBatchSize = 100;
            settings.HistoryEnabled = true;
            settings.Name = name;
            if (string.IsNullOrEmpty(settings.ServiceType))
            {
                settings.ServiceType = "StockQuote";
            }
        }

        public override string FriendlyName => name;

        public override string WebAddress => baseAddress;

        public override bool SupportsHistory => true;

        public static OnlineServiceSettings GetDefaultSettings()
        {
            return new OnlineServiceSettings()
            {
                Name = name,
                Address = baseAddress,
                ServiceType = "StockQuote",
                ApiKey = "",
                ApiRequestsPerMinuteLimit = 0,
                ApiRequestsPerDayLimit = 0,
                ApiRequestsPerMonthLimit = 100,
                HistoryEnabled = true,
                SplitHistoryEnabled = false,
                IntraDayEnabled = false, // set to true if user is paying for such a plan.
                QuoteBatchSize = 100,
            };
        }

        public static bool IsMySettings(OnlineServiceSettings settings)
        {
            return settings.Name == name;
        }

        protected override async Task<StockQuote[]> DownloadThrottledQuoteAsync(IEnumerable<string> symbols)
        {
            if (string.IsNullOrEmpty(this.Settings.ApiKey))
            {
                throw new Exception("API Key for MarketStack is missing");
            }
            // fetching the latest prices then.
            if (this.Settings.IntraDayEnabled)
            {
                Debug.WriteLine($"{this.FriendlyName} fetching {string.Join(",", symbols)} intraday data");
                var quotes = await this.DownloadTimeSeriesAsync(symbols, stockQuoteLatestUri, null);
                return quotes.ToArray();
            }
            return null;
        }


        protected override async Task<bool> DownloadThrottledQuoteHistoryAsync(StockQuoteHistory history)
        {
            if (history.NotFound)
            {
                // don't keep trying to download quotes that don't exist.
                return false;
            }
            if (string.IsNullOrEmpty(this.Settings.ApiKey))
            {
                throw new Exception("API Key for MarketStack is missing");
            }

            var earliest = history.EarliestTime.HasValue ? history.EarliestTime.Value : DateTime.Today.AddYears(-30);
            int years = (DateTime.Today.Year - earliest.Year) + 1;

            var entry = history.History.LastOrDefault();
            if (entry != null)
            {
                foreach (var range in history.GetMissingDataRanges(years))
                {
                    try
                    {
                        if (range.Start < range.End)
                        {
                            Debug.WriteLine($"{this.FriendlyName} fetching {history.Symbol} from {range.Start} to {range.End}");
                            var quotes = await this.DownloadTimeSeriesAsync(new string[] { history.Symbol }, stockQuoteUri, range);
                            if (quotes != null)
                            {
                                history.UpdateHistory(quotes, range);
                                history.LastRangeFetched = range;
                                this.OnHistoryAvailable(history);
                            }
                        }
                    }
                    catch (StockSymbolNotFoundException)
                    {
                        history.NotFound = true;
                    }
                    catch (StockQuoteNoDataException)
                    {
                        history.AddMissingDateRange(range);
                    }
                }
            }
            else
            {
                try
                {
                    var range = new DateRange(earliest, DateTime.Today);

                    DateTime today = DateTime.Today;
                    if (range.Start.Date == today && range.End.Date == today)
                    {
                        // then this was already handled by DownloadThrottledQuoteAsync
                    }
                    else
                    {
                        Debug.WriteLine($"{this.FriendlyName} fetching {history.Symbol} from {range.Start} to {range.End}");
                        var quotes = await this.DownloadTimeSeriesAsync(new string[] { history.Symbol }, stockQuoteUri, range);
                        if (quotes != null)
                        {
                            history.UpdateHistory(quotes, range);
                        }
                    }
                }
                catch (StockSymbolNotFoundException)
                {
                    history.NotFound = true;
                }
            }
            return true;
        }

        private async Task<List<StockQuote>> DownloadTimeSeriesAsync(IEnumerable<string> symbols, string apiEndpoint, DateRange range)
        {
            // Use https://api.marketstack.com/v2/eod with date_from and date_to in format yyyy-mm-dd
            // with limit=1000 and sort=ASC and symbols=symbol and page through as many pages needed to get
            // all the data. The API returns a JSON object with a "data" array containing the quotes and a 
            // pagination block containing limit, offset, count and total so we know how many pages to get.
            // The API also returns a "pagination" object with "limit", "offset", "count" and "total"
            // properties so we can know how many pages to get.
            if (this.stockQuotesForbidden)
            {
                return null;
            }

            int offset = 0;
            bool hasMore = true;
            List<StockQuote> quotes = new List<StockQuote>();
            while (hasMore)
            {
                var batch = string.Join(",", symbols);
                var uri = (range != null) ? string.Format(apiEndpoint, this.Settings.ApiKey, batch, range.Start.ToString("yyyy-MM-dd"), range.End.ToString("yyyy-MM-dd"), MaxPageLimit, offset)
                    : string.Format(stockQuoteLatestUri, this.Settings.ApiKey, batch); // intra-day request has fewer parameters.

                try
                {
                    await this.ThrottleSleep();
                    HttpClient client = new HttpClient();
                    //client.DefaultRequestHeaders.Add("User-Agent", userAgent);
                    client.DefaultRequestHeaders.Add("Accept", "application/json");
                    client.Timeout = TimeSpan.FromSeconds(30);
                    var msg = await client.GetAsync(uri);
                    if (!msg.IsSuccessStatusCode)
                    {
                        if (msg.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                        {
                            // ensure it sleeps again.
                            Debug.WriteLine($"{this.FriendlyName} http error {msg.StatusCode} TooManyRequests : {msg.ReasonPhrase}");
                            this.TooManyRequests();
                        }
                        else
                        {
                            if (msg.StatusCode == System.Net.HttpStatusCode.Forbidden)
                            {
                                // api key is not sufficient.
                                this.stockQuotesForbidden = true;
                            }
                            // hmmm, service is down right now?
                            throw new Exception($"{this.FriendlyName} http error {msg.StatusCode} Forbidden : {msg.ReasonPhrase}");
                        }
                    }
                    else
                    {
                        this.CountCall();
                        using (Stream stm = await msg.Content.ReadAsStreamAsync())
                        {
                            using (StreamReader sr = new StreamReader(stm, Encoding.UTF8))
                            {
                                string json = sr.ReadToEnd();
                                MarketStackData data = null;
                                try
                                {
                                    data = JsonConvert.DeserializeObject<MarketStackData>(json);
                                }
                                catch (Exception ex)
                                {
                                    // hmmm, probably needs debugging.
                                    Debug.WriteLine($"Error deserializing data for {batch}: {ex.Message}");
                                }

                                // Note: quotes that have no data will be simply missing from this list.
                                if (data != null && data.Data != null)
                                {
                                    foreach (var quote in data.Data)
                                    {
                                        // serialization mistakenly thinks date is UTC when it is not, it is the local market date with no timezone data.
                                        var utc = quote.Date.ToUniversalTime();
                                        var date = new DateTime(utc.Year, utc.Month, utc.Day);
                                        var sq = new StockQuote()
                                        {
                                            Name = quote.Name,
                                            Symbol = quote.Symbol,
                                            Date = date,
                                            Open = quote.Open.HasValue ? quote.Open.Value : 0,
                                            Close = quote.Close.HasValue ? quote.Close.Value : 0,
                                            High = quote.High.HasValue ? quote.High.Value : 0,
                                            Low = quote.Low.HasValue ? quote.Low.Value : 0,
                                            Volume = quote.Volume.HasValue ? quote.Volume.Value : 0,
                                            Downloaded = DateTime.Now
                                        };
                                        if (!quote.Close.HasValue)
                                        {
                                            // We need a closing price if we can find one.
                                            if (quote.Open.HasValue)
                                            {
                                                sq.Close = quote.Open.Value;
                                            }
                                            else if (quote.High.HasValue)
                                            {
                                                sq.Close = quote.High.Value;
                                            }
                                            else if (quote.Low.HasValue)
                                            {
                                                sq.Close = quote.Low.Value;
                                            }
                                        }
                                        quotes.Add(sq);
                                    }
                                    offset += data.Pagination.Count;
                                    hasMore = offset < data.Pagination.Total;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error downloading market data for symbol {batch}: {ex.Message}");
                    throw;
                }
            }

            return quotes;
        }

        /// <summary>
        /// Get an updated list of stock splits for the given security starting at the given date.
        /// </summary>
        /// <param name="security">the security to find splits for</param>
        /// <param name="dateFrom">The date to start from</param>
        /// <returns>The existing or updated list of stock splits</returns>
        /// <exception cref="StockSymbolNotFoundException">If there is no online data for this security</exception>
        /// <exception cref="Exception">If something else goes wrong</exception>
        public override async Task<IList<StockSplit>> UpdateStockSplits(Security security, DateTime dateFrom)
        {
            Securities container = security.Parent as Securities;
            if (container == null)
            {
                throw new Exception("Security has no parent Securities container");
            }
            MyMoney money = container.Parent as MyMoney;
            if (money == null)
            {
                throw new Exception("Could not find parent MyMoney object");
            }

            var splits = money.StockSplits; // get existing data.

            var symbol = security.Symbol;
            if (string.IsNullOrEmpty(symbol))
            {
                throw new Exception("Security has no ticker symbol");
            }

            var existing = splits.GetStockSplitsForSecurity(security);

            if (stockSplitsForbidden)
            {
                return existing;
            }

            var uri = string.Format(stockSplitsUri, this.Settings.ApiKey, symbol, dateFrom.ToString("yyyy-MM-dd"));
            try
            {
                HttpClient client = new HttpClient();
                //client.DefaultRequestHeaders.Add("User-Agent", userAgent);
                client.DefaultRequestHeaders.Add("Accept", "application/json");
                client.Timeout = TimeSpan.FromSeconds(30);
                var msg = await client.GetAsync(uri);
                if (!msg.IsSuccessStatusCode)
                {
                    if (msg.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                    {
                        // ensure it sleeps again.
                        Debug.WriteLine($"{this.FriendlyName} http error {msg.StatusCode} : {msg.ReasonPhrase}");
                        this.TooManyRequests();
                    }
                    else if (msg.StatusCode == System.Net.HttpStatusCode.UnprocessableContent)
                    {
                        throw new StockSymbolNotFoundException(symbol, msg.StatusCode.ToString());
                    }
                    else
                    {
                        if (msg.StatusCode == System.Net.HttpStatusCode.Forbidden)
                        {
                            // api key is not sufficient.
                            this.stockSplitsForbidden = true;
                        }
                        // hmmm, service is down right now?
                        throw new Exception($"{this.FriendlyName} http error {msg.StatusCode} : {msg.ReasonPhrase}");
                    }
                }
                else
                {
                    this.CountCall();
                    using (Stream stm = await msg.Content.ReadAsStreamAsync())
                    {
                        using (StreamReader sr = new StreamReader(stm, Encoding.UTF8))
                        {
                            MarketStackSplits data = null;
                            string json = sr.ReadToEnd();
                            try
                            {
                                data = JsonConvert.DeserializeObject<MarketStackSplits>(json);
                            }
                            catch (Exception ex)
                            {
                                // hmmm, probably needs debugging.
                                Debug.WriteLine($"Error deserializing data for {symbol}: {ex.Message}");
                            }
                            if (data != null && data.Data != null && data.Data.Count > 0)
                            {
                                using var scope = splits.CreateUpdateScope();

                                var earliestSplit = data.Data[0].Date;

                                foreach (var quote in data.Data)
                                {
                                    if (quote.SplitFactor.HasValue)
                                    {
                                        var (numerator, denominator) = FractionHelper.ToFraction(quote.SplitFactor.Value);
                                        var found = false;
                                        foreach (var e in existing)
                                        {
                                            if (e.Date.Date == quote.Date.Date)
                                            {
                                                // then we already have it, make sure factor matches.
                                                // double check the numbers match!
                                                found = true;
                                                if (e.Numerator != numerator || e.Denominator != denominator)
                                                {
                                                    Debug.WriteLine($"Correcting {symbol} split on {e.Date.Date} ");
                                                    Debug.WriteLine($"Old split data is {e.Numerator} / {e.Denominator} ");
                                                    Debug.WriteLine($"New split data is {numerator} / {denominator} ");
                                                    e.Numerator = numerator;
                                                    e.Denominator = denominator;
                                                }
                                                break;
                                            }
                                        }
                                        if (!found)
                                        {
                                            var s = new StockSplit();
                                            s.Date = quote.Date.Date;
                                            s.Numerator = numerator;
                                            s.Denominator = denominator;
                                            s.Security = security;
                                            splits.AddStockSplit(s);
                                        }
                                    }
                                }

                                // Remove existing splits that were not found in the given list.
                                foreach (var e in existing.ToArray())
                                {
                                    bool found = false;
                                    foreach (var quote in data.Data)
                                    {
                                        if (quote.Date.Date == e.Date.Date)
                                        {
                                            found = true;
                                            break;
                                        }
                                    }
                                    if (!found)
                                    {
                                        Debug.WriteLine($"Removing incorrect {symbol} split on {e.Date.Date}");
                                        splits.Remove(e);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error downloading stock splits for symbol {symbol}: {ex.Message}");
                throw;
            }

            return splits.GetStockSplitsForSecurity(security);
        }

        public static class FractionHelper
        {
            public static (long Numerator, long Denominator) ToFraction(decimal value)
            {
                int[] bits = decimal.GetBits(value);

                int scale = (bits[3] >> 16) & 0x7F;
                long denominator = 1;

                for (int i = 0; i < scale; i++)
                    denominator *= 10;

                long numerator =
                    ((long)(uint)bits[2] << 32) |
                    (uint)bits[0];

                numerator += ((long)(uint)bits[1] << 32);

                long gcd = Gcd(Math.Abs(numerator), denominator);

                return (numerator / gcd, denominator / gcd);
            }

            private static long Gcd(long a, long b)
            {
                while (b != 0)
                {
                    long t = b;
                    b = a % b;
                    a = t;
                }
                return a;
            }
        }
    }

    public class MarketStackPagination
    {
        [JsonProperty("limit")]
        public int Limit { get; set; }
        [JsonProperty("offset")]
        public int Offset { get; set; }
        [JsonProperty("count")]
        public int Count { get; set; }
        [JsonProperty("total")]
        public int Total { get; set; }
    }

    public class MarketStackQuote
    {
        [JsonProperty("date")]
        public DateTime Date { get; set; }
        [JsonProperty("open")]
        public decimal? Open { get; set; }
        [JsonProperty("high")]
        public decimal? High { get; set; }
        [JsonProperty("low")]
        public decimal? Low { get; set; }
        [JsonProperty("close")]
        public decimal? Close { get; set; }     // bugbug sometimes it returns null for "close"
        [JsonProperty("volume")]
        public long? Volume { get; set; } // bugbug sometimes it returns null for "volume"
        [JsonProperty("name")]
        public string Name { get; set; }
        [JsonProperty("asset_type")]
        public string AssetType { get; set; }
        [JsonProperty("price_currency")]
        public string Currency { get; set; }
        [JsonProperty("symbol")]
        public string Symbol { get; set; }
    }

    public class MarketStackData
    {
        [JsonProperty("pagination")]
        public MarketStackPagination Pagination { get; set; }
        [JsonProperty("data")]
        public List<MarketStackQuote> Data { get; set; }

    }

    public class MarketStackSplit
    {
        [JsonProperty("symbol")]
        public string Symbol { get; set; }

        [JsonProperty("date")]
        public DateTime Date { get; set; }

        [JsonProperty("split_factor")]
        public decimal? SplitFactor{ get; set; }
    }

    public class MarketStackSplits
    {
        [JsonProperty("pagination")]
        public MarketStackPagination Pagination { get; set; }
        [JsonProperty("data")]
        public List<MarketStackSplit> Data { get; set; }
    }
}
