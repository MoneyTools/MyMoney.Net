using System;
using System.Diagnostics;
using System.Xml;
using System.Xml.Serialization;
using Walkabout.Utilities;

namespace Walkabout.StockQuotes
{
    public class StockQuoteThrottle
    {
        private DateTime _lastCall = DateTime.MinValue;
        private int _callsThisMinute;
        private int _callsToday;
        private int _callsThisMonth;
        private string _filename;
        private bool _allowOne;
        private readonly object _sync = new object();
        private readonly object _saveLock = new object();
        private readonly DelayedActions saveActions = new DelayedActions();

        public StockQuoteThrottle()
        {
        }

        public string FileName
        {
            get { return this._filename; }
            set { this._filename = value; }
        }

        [XmlIgnore]
        public OnlineServiceSettings Settings { get; set; }

        public DateTime LastCall
        {
            get { return this._lastCall; }
            set { this._lastCall = value; }
        }

        public int CallsThisMinute
        {
            get { return this._callsThisMinute; }
            set { this._callsThisMinute = value; }
        }

        public int CallsToday
        {
            get { return this._callsToday; }
            set { this._callsToday = value; }
        }

        public int CallsThisMonth
        {
            get { return this._callsThisMonth; }
            set { this._callsThisMonth = value; }
        }

        private void CheckResetCounters()
        {
            lock (this._sync)
            {
                var now = DateTime.Now;
                int billingDay = Math.Max(1, this.Settings.BillingDayOfMonth);
                int dayInCurrentMonth = Math.Min(billingDay, DateTime.DaysInMonth(now.Year, now.Month));
                var monthlyResetDate = new DateTime(now.Year, now.Month, dayInCurrentMonth);
                if (now.Date < monthlyResetDate)
                {
                    var previousMonth = now.AddMonths(-1);
                    int dayInPreviousMonth = Math.Min(billingDay, DateTime.DaysInMonth(previousMonth.Year, previousMonth.Month));
                    monthlyResetDate = new DateTime(previousMonth.Year, previousMonth.Month, dayInPreviousMonth);
                }

                if (this._lastCall < monthlyResetDate)
                {
                    this._callsThisMonth = 0;
                }

                if (now.Date != this._lastCall.Date)
                {
                    this._callsToday = 0;
                    this._callsThisMinute = 0;
                }
                else if (now.Hour != this._lastCall.Hour || now.Minute != this._lastCall.Minute)
                {
                    this._callsThisMinute = 0;
                }
            }
        }

        public void RecordCall()
        {
            lock (this._sync)
            {
                this.CheckResetCounters();
                this._callsThisMonth++;
                this._callsToday++;
                this._callsThisMinute++;
                this._lastCall = DateTime.Now;
            }
            this.saveActions.StartDelayedAction("save", this.Save, TimeSpan.FromSeconds(1));
        }

        /// <summary>
        /// Get throttled sleep amount in milliseconds.
        /// </summary>
        /// <returns></returns>
        public int GetSleep()
        {
            if (this._allowOne)
            {
                this._allowOne = false;
                return 0;
            }
            this.CheckResetCounters();
            int result = 0;
            if (this.Settings.ApiRequestsPerMonthLimit != 0 && this._callsThisMonth >= this.Settings.ApiRequestsPerMonthLimit)
            {
                throw new StockQuoteThrottledException(Walkabout.Properties.Resources.StockServiceMonthlyQuotaExceeded)
                {
                    MonthlyLimitReached = true
                };
            }
            else if (this.Settings.ApiRequestsPerDayLimit != 0 && this._callsToday >= this.Settings.ApiRequestsPerDayLimit)
            {
                throw new StockQuoteThrottledException(Walkabout.Properties.Resources.StockServiceDailyQuotaExceeded)
                {
                    DailyLimitReached = true
                };
            }
            else if (this.Settings.ApiRequestsPerMinuteLimit != 0 && this._callsThisMinute >= this.Settings.ApiRequestsPerMinuteLimit)
            {
                result = 61000; // sleep to next minute.
            }
            return result;
        }

        public void Save()
        {
            lock (this._saveLock)
            {
                var fullPath = System.IO.Path.Combine(ProcessHelper.AppDataPath, this._filename);
                XmlSerializer s = new XmlSerializer(typeof(StockQuoteThrottle));
                XmlWriterSettings settings = new XmlWriterSettings();
                settings.Indent = true;
                using (XmlWriter w = XmlWriter.Create(fullPath, settings))
                {
                    s.Serialize(w, this);
                }
            }
        }

        public static StockQuoteThrottle Load(string filename)
        {
            try
            {
                var fullPath = System.IO.Path.Combine(ProcessHelper.AppDataPath, filename);
                if (System.IO.File.Exists(fullPath))
                {
                    XmlSerializer s = new XmlSerializer(typeof(StockQuoteThrottle));
                    using (XmlReader r = XmlReader.Create(fullPath))
                    {
                        var throttle = (StockQuoteThrottle)s.Deserialize(r);
                        throttle.FileName = filename;
                        return throttle;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error in {filename}: {ex}");
            }
            return new StockQuoteThrottle() { FileName = filename };
        }

        internal void TooManyRequests()
        {
            this._lastCall = DateTime.Now;
            if (this.Settings.ApiRequestsPerMinuteLimit != 0)
            {
                this._callsThisMinute = this.Settings.ApiRequestsPerMinuteLimit;
            }
            else if (this.Settings.ApiRequestsPerDayLimit != 0)
            {
                this._callsToday = this.Settings.ApiRequestsPerDayLimit;
            }
            else if (this.Settings.ApiRequestsPerMonthLimit != 0)
            {
                this._callsThisMonth = this.Settings.ApiRequestsPerMonthLimit;
            }
        }

        internal void AllowOne()
        {
            // for TestApiKey we want to allow one call through regardless of throttle state.
            this._allowOne = true;
        }
    }

}
