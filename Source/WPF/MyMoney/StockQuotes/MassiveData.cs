using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;
using Walkabout.Properties;

namespace Walkabout.StockQuotes
{
    /// <summary>
    /// This class encapsulates the REST API on the https:/// stock service.
    /// </summary>
    internal class MassiveData : ThrottledStockQuoteService
    {
        private static readonly string name = "Massive";
        private static readonly string baseAddress = "https://api.massive.com/";
        // {0}=symbol
        private const string stockQuoteUri = "https://api.massive.com/v2/aggs/ticker/{0}/prev?adjusted=true";
        private const string authorizationHeader = "Bearer {0}";

        public MassiveData(OnlineServiceSettings settings, string logPath) : base(settings, logPath)
        {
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
                ServiceType = "StockQuote",
                Address = baseAddress,
                OldName = "Polygon",
                ApiKey = "",
                ApiRequestsPerMinuteLimit = 5,
                ApiRequestsPerDayLimit = 0,
                ApiRequestsPerMonthLimit = 0,
                QuoteBatchSize = 1,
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
                throw new Exception("API Key for Massive is missing");
            }
            // This takes a long time when throttled to 5 api calls per minute!                      
            string symbol = symbols.First();
            Debug.Assert(symbols.Count() == 1, "Internal error: QuoteBatchSize is 1 so we are expecting only one symbol here.");
            Debug.WriteLine($"Polygon: DownloadThrottledQuoteAsync {symbol}");
            string uri = string.Format(stockQuoteUri, symbol);
            string bearer = string.Format(authorizationHeader, this.Settings.ApiKey);
            HttpClient client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", userAgent);
            client.DefaultRequestHeaders.Add("Authorization", bearer);
            client.Timeout = TimeSpan.FromSeconds(30);
            var msg = await client.GetAsync(uri, this.TokenSource.Token);
            if (!msg.IsSuccessStatusCode)
            {
                throw new Exception(this.FriendlyName + " http error " + msg.StatusCode + ": " + msg.ReasonPhrase);
            }
            else
            {
                this.CountCall();
                using (Stream stm = await msg.Content.ReadAsStreamAsync())
                {
                    using (StreamReader sr = new StreamReader(stm, Encoding.UTF8))
                    {
                        string json = sr.ReadToEnd();
                        JObject o = JObject.Parse(json);
                        StockQuote quote = this.ParseStockQuote(o);
                        if (quote == null || quote.Symbol == null)
                        {
                            throw new StockSymbolNotFoundException(symbol, Resources.StockQuoteNoData);
                        }
                        else if (string.Compare(quote.Symbol, symbol, StringComparison.OrdinalIgnoreCase) != 0)
                        {
                            throw new StockSymbolNotFoundException(symbol, string.Format(Walkabout.Properties.Resources.DifferentSymbolReturned, symbol, quote.Symbol));
                        }
                        else
                        {
                            return new StockQuote[] { quote };
                        }
                    }
                }
            }
        }

        private StockQuote ParseStockQuote(JObject child)
        {
            // See https://polygon.io/docs/stocks/get_v2_aggs_ticker__stocksticker__prev

            var quote = new StockQuote() { Downloaded = DateTime.Now };
            JToken value;
            if (child.TryGetValue("ticker", StringComparison.Ordinal, out value) && value.Type != JTokenType.Null)
            {
                quote.Symbol = (string)value;
            }
            if (child.TryGetValue("results", StringComparison.Ordinal, out value) && value.Type == JTokenType.Array)
            {
                JArray array = (JArray)value;
                if (array.First.Type == JTokenType.Object)
                {
                    JObject price = (JObject)array.First;
                    if (price.TryGetValue("c", StringComparison.Ordinal, out value) && value.Type != JTokenType.Null)
                    {
                        quote.Close = (decimal)value;
                    }
                    if (price.TryGetValue("h", StringComparison.Ordinal, out value) && value.Type != JTokenType.Null)
                    {
                        quote.High = (decimal)value;
                    }
                    if (price.TryGetValue("l", StringComparison.Ordinal, out value) && value.Type != JTokenType.Null)
                    {
                        quote.Low = (decimal)value;
                    }
                    if (price.TryGetValue("o", StringComparison.Ordinal, out value) && value.Type != JTokenType.Null)
                    {
                        quote.Open = (decimal)value;
                    }
                    if (price.TryGetValue("v", StringComparison.Ordinal, out value) && value.Type != JTokenType.Null)
                    {
                        quote.Volume = (decimal)value;
                    }
                    if (price.TryGetValue("t", StringComparison.Ordinal, out value) && value.Type != JTokenType.Null)
                    {
                        long ticks = (long)value;
                        quote.Date = DateTimeOffset.FromUnixTimeMilliseconds(ticks).LocalDateTime;
                    }
                }
            }
            else
            {
                return null;
            }
            return quote;
        }

        protected override async Task<bool> DownloadThrottledQuoteHistoryAsync(StockQuoteHistory history)
        {
            if (this.Settings.HistoryEnabled)
            {
                // TODO: does Massive support this?
            }
            await Task.CompletedTask;
            return false;
        }

    }

}
