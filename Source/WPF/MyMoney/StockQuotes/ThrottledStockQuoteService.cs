using ModernWpf.Controls;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Walkabout.Data;
using Walkabout.Properties;

namespace Walkabout.StockQuotes
{
    /// <summary>
    /// The DownloadThrottledQuoteAsync or DownloadThrottledQuoteHistoryAsync implementation raise this exception to signal to
    /// the ThrottledStockQuoteService that an error occurred because of throttling limits.
    /// </summary>
    internal class StockQuoteThrottledException : Exception
    {
        public StockQuoteThrottledException(string msg) : base(msg) { }
        public bool MonthlyLimitReached { get; set; }
        public bool DailyLimitReached { get; set; }
        public bool MinuteLimitReached { get; set; }
    }

    /// <summary>
    /// Means the service is returning no data.
    /// </summary>
    internal class StockQuoteNoDataException : Exception
    {
        public StockQuoteNoDataException(string msg) : base(msg) 
        {
        }
    }


    /// <summary>
    /// This class implements throttling on the stock service API based on the given StockServiceSettings
    /// and calls the abstract DownloadThrottledQuoteAsync or DownloadThrottledQuoteHistoryAsync within those throttling limits.
    /// </summary>
    public abstract class ThrottledStockQuoteService : IStockQuoteService
    {
        protected const string userAgent = "Mozilla/4.0 (compatible; MSIE 6.0; Windows NT 5.1;)";
        private readonly char[] illegalUrlChars = new char[] { ' ', '\t', '\n', '\r', '/', '+', '=', '&', ':' };
        private readonly OnlineServiceSettings _settings;
        private HashSet<string> _pending = new HashSet<string>();
        private readonly HashSet<string> _retry = new HashSet<string>();
        private int _completed;
        private CancellationTokenSource _source;
        private bool _cancelled;
        private bool _suspended;
        private bool _disabled; // service is returning errors.
        private Task _downloadTask;
        private readonly string _logPath;
        private readonly StockQuoteThrottle _throttle;

        public ThrottledStockQuoteService(OnlineServiceSettings settings, string logPath)
        {
            settings.Name = this.FriendlyName;
            this._settings = settings;

            string filename = string.Format("{0}Throttle.xml", this.FriendlyName);
            this._throttle = StockQuoteThrottle.Load(filename);
            this._throttle.Settings = settings;
            this._logPath = logPath;
        }

        protected OnlineServiceSettings Settings => this._settings;

        protected CancellationTokenSource TokenSource => this._source;

        public abstract string FriendlyName { get; }

        public abstract string WebAddress { get; }

        public abstract bool SupportsHistory { get; }

        public bool IsEnabled => !string.IsNullOrEmpty(this._settings?.ApiKey);

        public int PendingCount { get { return this._pending.Count; } }

        public int DownloadsCompleted { get { return this._completed; } }

        public string LogFolder => this._logPath;

        public void Cancel()
        {
            this._cancelled = true;
            if (this._source != null)
            {
                this._source.Cancel();
            }
        }

        public event EventHandler<StockQuote> QuoteAvailable;

        protected void OnQuoteAvailable(StockQuote quote)
        {
            if (QuoteAvailable != null)
            {
                QuoteAvailable(this, quote);
            }
        }

        public event EventHandler<StockQuoteHistory> HistoryAvailable;


        protected void OnHistoryAvailable(StockQuoteHistory history)
        {
            if (HistoryAvailable != null)
            {
                HistoryAvailable(this, history);
            }
        }


        public event EventHandler<StockSymbolNotFoundException> SymbolNotFound;

        protected void OnSymbolNotFound(StockSymbolNotFoundException se)
        {
            if (SymbolNotFound != null)
            {
                SymbolNotFound(this, se);
            }
        }

        public event EventHandler<string> DownloadError;

        protected void OnError(string message)
        {
            if (DownloadError != null)
            {
                DownloadError(this, message);
            }
        }

        public event EventHandler<DownloadCompleteEventArgs> Complete;

        protected void OnComplete(bool complete, string message)
        {
            if (Complete != null)
            {
                Complete(this, new DownloadCompleteEventArgs() { Message = message, Complete = complete });
            }
        }

        public event EventHandler<bool> Suspended;

        protected void OnSuspended(bool suspended)
        {
            this._suspended = suspended;
            if (Suspended != null)
            {
                Suspended(this, suspended);
            }
        }

        public bool IsSuspended { get { return this._suspended; } }

        public void BeginFetchQuotes(List<string> symbols)
        {
            if (this._disabled || symbols.Count == 0)
            {
                return;
            }

            if (string.IsNullOrEmpty(this._settings.ApiKey))
            {
                this.OnComplete(true, Resources.ConfigureStockQuoteService);
                return;
            }

            if (this._pending == null)
            {
                this._pending = new HashSet<string>();
            }

            lock (this._pending)
            {
                // merge the lists.
                foreach (var symbol in symbols)
                {
                    this._pending.Add(symbol);
                }
            }

            if (this._downloadTask == null)
            {
                this._cancelled = false;
                this._source = new CancellationTokenSource();
                this._downloadTask = Task.Run(this.DownloadQuotes, this._source.Token);
            }
        }

        private async Task DownloadQuotes()
        {
            try
            {
                var batchSize = this._settings.QuoteBatchSize;
                if (batchSize <= 0)
                {
                    batchSize = 1;
                }
                while (!this._cancelled && !this._disabled && !string.IsNullOrEmpty(this._settings.ApiKey))
                {
                    int remaining = 0;
                    List<string> symbols = new List<string>();
                    lock (this._pending)
                    {
                        if (this._pending.Count == 0)
                        {
                            lock (this._retry)
                            {
                                foreach (var item in this._retry)
                                {
                                    this._completed--;
                                    this._pending.Add(item);
                                }
                                this._retry.Clear();
                            }
                        }
                        remaining = this._pending.Count;
                        while (symbols.Count < batchSize && remaining > 0)
                        {
                            var symbol = this._pending.FirstOrDefault();
                            this._pending.Remove(symbol);
                            if (symbol.IndexOfAny(this.illegalUrlChars) >= 0)
                            {
                                // since we are passing the symbol on an HTTP URI line, we can't pass Uri illegal characters...
                                var msg = string.Format(Resources.SkippingSecurityIllegalSymbol, symbol);
                                this.OnSymbolNotFound(new StockSymbolNotFoundException(symbol, msg));
                            }
                            else if (!string.IsNullOrEmpty(symbol))
                            {
                                symbols.Add(symbol);
                            }
                            remaining = this._pending.Count;
                        }
                    }
                    if (symbols.Count == 0)
                    {
                        // done!
                        break;
                    }
                    // even if it fails, we consider the job complete (from a progress point of view).
                    this._completed += symbols.Count;
                    this._cancelled = !await this.ServiceCallErrorHandling(symbols, async () =>
                    {
                        // this service doesn't want too many calls per second.
                        var quotes = await this.DownloadThrottledQuoteAsync(symbols);
                        if (quotes != null)
                        {
                            foreach (var quote in quotes)
                            {
                                this.OnQuoteAvailable(quote);
                            }                        
                        }
                    });
                }
            }
            catch (StockSymbolNotFoundException se)
            {
                this.OnSymbolNotFound(se);
            }
            catch (Exception ex)
            {
                this.OnError(ex.Message);
            }
            this._completed = 0;
            if (this.PendingCount == 0)
            {
                this.OnComplete(true, string.Format(Resources.DownloadComplete, this.FriendlyName));
            }
            else
            {
                this.OnComplete(false, string.Format(Resources.DownloadCancelled, this.FriendlyName));
            }
            this._downloadTask = null;
        }

        protected async Task ThrottleSleep()
        {
            int ms = this._throttle.GetSleep();
            while (ms > 0)
            {
                string suffix = (ms > 1000) ? "seconds" : "ms";
                int amount = (ms > 1000) ? ms / 1000 : ms;
                this.OnError(string.Format(Resources.StockQuoteRequiresSleep, this.FriendlyName, suffix, amount));

                this.OnSuspended(true);
                while (!this._cancelled && ms > 0)
                {
                    await Task.Delay(1000);
                    ms -= 1000;
                }
                this.OnSuspended(false);
                ms = this._throttle.GetSleep();
            }
            if (this._cancelled)
            {
                throw new OperationCanceledException();
            }
        }

        public async Task<string> TestApiKeyAsync(string apiKey, string ticker)
        {
            try
            {
                this._source = new CancellationTokenSource();
                this._throttle.AllowOne();
                var quotes = await this.DownloadThrottledQuoteAsync(new string[] { ticker });
                return string.Empty;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        protected abstract Task<StockQuote[]> DownloadThrottledQuoteAsync(IEnumerable<string> symbols);
        protected abstract Task<bool> DownloadThrottledQuoteHistoryAsync(StockQuoteHistory history);

        public async Task<bool> UpdateHistory(StockQuoteHistory history)
        {
            if (this._disabled)
            {
                return false;
            }

            var pending = this._downloadTask;
            while (pending != null)
            {
                // we are busy downloading latest quotes, so wait on updating history until that is done.
                await pending;
                if (this._cancelled)
                {
                    // then the update quotes was cancelled so we should bail also.
                    return false;
                }
                pending = this._downloadTask;
            }

            bool updated = false;
            this._cancelled = false;
            this._source = new CancellationTokenSource();
            string symbol = history.Symbol;
            
            // this service doesn't want too many calls per second.
            bool cancelled = !await this.ServiceCallErrorHandling(new string[] { symbol }, async () =>
            {
                updated = await this.DownloadThrottledQuoteHistoryAsync(history);
            });
            if (updated)
            {
                history.Save(this._logPath);
            }

            this.OnComplete(this.PendingCount == 0, null);

            return cancelled;
        }

        /// <summary>
        /// Get an updated list of stock splits for the given security starting at the given date.
        /// </summary>
        /// <param name="security">the security to find splits for</param>
        /// <param name="dateFrom">The date to start from</param>
        /// <returns>The existing or updated list of stock splits</returns>
        /// <exception cref="StockSymbolNotFoundException">If there is no online data for this security</exception>
        /// <exception cref="Exception">If something else goes wrong</exception>
        public virtual async Task<IList<StockSplit>> UpdateStockSplits(Security security, DateTime dateFrom)
        {
            // You can only call this if the Settings
            if (this.Settings.SplitHistoryEnabled)
            {
                throw new InvalidOperationException(string.Format(Resources.SplitHistoryNotEnabled, this.FriendlyName));
            }
            await Task.CompletedTask;
            throw new NotImplementedException();
        }

        protected void CountCall()
        {
            this._throttle.RecordCall();
        }

        private async Task<bool> ServiceCallErrorHandling(IList<string> symbols, Func<Task> action)
        {
            Exception ex = null;
            try
            {
                await this.ThrottleSleep();
                await action();
            }
            catch (HttpRequestException he)
            {
                if (he.InnerException is System.Net.WebException we)
                {
                    if (we.Status != WebExceptionStatus.RequestCanceled)
                    {
                        var symbolsJoined = string.Join(",", symbols);
                        this.OnError(string.Format(Resources.ErrorFetchingSymbols, symbolsJoined) + "\r\n" + we.Message);
                    }
                    else
                    {
                        // we cancelled, so bail. 
                        this._cancelled = true;

                        return false;
                    }

                    HttpWebResponse http = we.Response as HttpWebResponse;
                    if (http != null)
                    {
                        // certain http error codes are fatal.
                        switch (http.StatusCode)
                        {
                            case HttpStatusCode.ServiceUnavailable:
                            case HttpStatusCode.InternalServerError:
                            case HttpStatusCode.Unauthorized:
                                this.OnError(http.StatusDescription);
                                this._cancelled = true;
                                return false;
                        }
                    }
                }
                else
                {
                    ex = he;
                }
            }
            catch (System.Threading.Tasks.TaskCanceledException)
            {
                return false;
            }
            catch (StockQuoteThrottledException te)
            {
                if (te.MonthlyLimitReached)
                {
                    this._throttle.CallsThisMonth = this.Settings.ApiRequestsPerMonthLimit;
                    this.OnError(te.Message);
                }
                else if (te.DailyLimitReached)
                {
                    this._throttle.CallsToday = this.Settings.ApiRequestsPerDayLimit;
                    this.OnError(te.Message);
                }
                else
                {
                    this._throttle.CallsThisMinute = this.Settings.ApiRequestsPerMinuteLimit;
                }
                return false;
            }
            catch (StockSymbolNotFoundException se)
            {
                this.OnSymbolNotFound(se);
            }
            catch (Exception e)
            {
                // service is failing, so no point trying again right now.
                this._disabled = true;
                ex = e;
                // assume this might be api limit related, and mark the fact we've used up our quota.
                this._throttle.CallsThisMinute += this._settings.ApiRequestsPerMinuteLimit;
            }

            if (ex != null)
            {
                var symbolsJoined = string.Join(",", symbols);
                string message = string.Format(Resources.ErrorFetchingSymbols, symbolsJoined) + "\r\n" + ex.Message;
                lock (this._retry)
                {
                    foreach (var symbol in symbols)
                    {
                        this._retry.Add(symbol);
                    }
                }
                this.OnComplete(this.PendingCount == 0, message);
            }
            return true;
        }

        internal void TooManyRequests()
        {
            this._throttle.TooManyRequests();
        }
    }
}
