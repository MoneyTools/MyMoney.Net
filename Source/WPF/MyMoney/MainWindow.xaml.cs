using Microsoft.Win32;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Linq;
using Walkabout.Assistance;
using Walkabout.Attachments;
using Walkabout.Charts;
using Walkabout.Configuration;
using Walkabout.Controls;
using Walkabout.Data;
using Walkabout.Dialogs;
using Walkabout.Help;
using Walkabout.Importers;
using Walkabout.Interfaces.Reports;
using Walkabout.Interfaces.Views;
using Walkabout.Ofx;
using Walkabout.Reports;
using Walkabout.Setup;
using Walkabout.StockQuotes;
using Walkabout.Taxes;
using Walkabout.Utilities;
using Walkabout.Views;
using Walkabout.Views.Controls;
using System.Xml.Serialization;
using System.Data;




#if PerformanceBlocks
using Walkabout.PerformanceProvider;
#endif

namespace Walkabout
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window, IServiceProvider, IStatusService, IViewNavigator
    {
        #region PROPERTIES PRIVATE

        internal static Uri DownloadSite = new Uri("https://lovettsoftwarestorage.blob.core.windows.net/downloads/MyMoney/");
        internal static string DefaultInstallUrl = "https://moneytools.github.io/MyMoney.Net/#Basics/install";

        private readonly DelayedActions delayedActions = new DelayedActions();
        private readonly Settings settings;
        private readonly UndoManager navigator;
        private readonly UndoManager manager;
        private AttachmentManager attachmentManager;
        private StatementManager statementManager;
        private bool canSave;
        private IDatabase database;
        private DatabaseSettings databaseSettings = new DatabaseSettings();
        private ILogger log = Log.GetLogger("MainWindow");

        internal MyMoney myMoney = new MyMoney();
        private ChangeTracker tracker;
        private FileSystemWatcher importWatcher;
        private ClipboardMonitor clipboardMonitor;

        //---------------------------------------------------------------------
        // The Toolbox controls
        private readonly AccountsControl accountsControl;
        private readonly CategoriesControl categoriesControl;
        private readonly PayeesControl payeesControl;
        private readonly SecuritiesControl securitiesControl;
        private RentsControl rentsControl;
        private ReportsControl reportsControl;
        private RetirementControl retirementControl;

        private string caption;
        private BalanceControl balanceControl;

        private ExchangeRateService exchangeRates;
        private StockQuoteManager quotes;
        private StockQuoteCache cache;
        private readonly int mainThreadId;
        private uint loadTime = NativeMethods.TickCount;
        private readonly RecentFilesMenu recentFilesMenu;
        private AnimatedMessage animatedStatus;
        private OfxDownloadController ofxController;
        #endregion

        #region CONSTRUCTORS

        public MainWindow()
        {
            UiDispatcher.CurrentDispatcher = this.Dispatcher;
        }

        public MainWindow(Settings settings)
        {
#if PerformanceBlocks
            using var block = PerformanceBlock.Create(ComponentId.Money, CategoryId.View, MeasurementId.MainWindowInitialize);
#endif
            UiDispatcher.CurrentDispatcher = this.Dispatcher;
            this.settings = settings;
            this.settings.PropertyChanged += this.OnSettingsChanged;

            this.attachmentManager = new AttachmentManager(this.myMoney);
            this.attachmentManager.AttachmentDirectory = settings.AttachmentDirectory;

            this.statementManager = new StatementManager(this.myMoney);
            this.statementManager.StatementsDirectory = settings.StatementsDirectory;

            var stockService = settings.StockServiceSettings;
            if (stockService == null)
            {
                settings.StockServiceSettings = new List<OnlineServiceSettings>();
            }

            Walkabout.Utilities.UiDispatcher.CurrentDispatcher = this.Dispatcher;
            this.mainThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
            this.OnThemeChanged(settings.Theme);
            this.ParseCommandLine();

            this.navigator = new UndoManager(1000); // view state stack
            this.manager = new UndoManager(1000);

            this.InitializeComponent();

            //-----------------------------------------------------------------
            // ACCOUNTS CONTROL
            this.accountsControl = new AccountsControl();
            this.accountsControl.Site = this;
            this.accountsControl.TabIndex = 1;
            this.accountsControl.Name = "AccountsControl";
            this.accountsControl.MyMoney = this.myMoney;
            this.accountsControl.DatabaseSettings = this.databaseSettings;
            this.accountsControl.SyncAccount += new EventHandler<ChangeEventArgs>(this.OnAccountsPanelSyncAccount);
            this.accountsControl.BalanceAccount += new EventHandler<ChangeEventArgs>(this.OnAccountsPanelBalanceAccount);
            this.accountsControl.ShowTransfers += new EventHandler<ChangeEventArgs>(this.OnAccountsPanelShowTransfers);
            this.accountsControl.DisplayClosedAccounts = this.settings.DisplayClosedAccounts;

            //-----------------------------------------------------------------
            // CATEGORIES CONTROL
            this.categoriesControl = new CategoriesControl();
            this.categoriesControl.TabIndex = 2;
            this.categoriesControl.Name = "CategoriesControl";
            this.categoriesControl.MyMoney = this.myMoney;
            this.categoriesControl.Site = this;

            //-----------------------------------------------------------------
            // PAYEES CONTROL
            this.payeesControl = new PayeesControl();
            this.payeesControl.TabIndex = 3;
            this.payeesControl.Name = "PayeesControl";
            this.payeesControl.MyMoney = this.myMoney;
            this.payeesControl.Site = this;

            //-----------------------------------------------------------------
            // STOCKS CONTROL
            this.securitiesControl = new SecuritiesControl();
            this.securitiesControl.TabIndex = 5;
            this.securitiesControl.Name = "SecuritiesControl";
            this.securitiesControl.MyMoney = this.myMoney;

            this.UpdateRentalManagement();

            //-----------------------------------------------------------------
            // Set the default view to be the Transaction view
            this.SetCurrentView<TransactionsView>();
            this.navigator.Pop();

            //-----------------------------------------------------------------
            // These events must be set after view.ServiceProvider is set
            //
            this.accountsControl.SelectionChanged += new EventHandler(this.OnSelectionChangeFor_Account);
            this.categoriesControl.SelectionChanged += new EventHandler(this.OnSelectionChangeFor_Categories);
            this.categoriesControl.GroupSelectionChanged += new EventHandler(this.OnSelectionChangeFor_CategoryGroup);
            this.categoriesControl.SelectedTransactionChanged += new EventHandler(this.CategoriesControl_SelectedTransactionChanged);
            this.payeesControl.SelectionChanged += new EventHandler(this.OnSelectionChangeFor_Payees);
            this.securitiesControl.SelectionChanged += new EventHandler(this.OnSelectionChangeFor_Securities);

            //-----------------------------------------------------------------
            // Setup the "file import" module
            //
            this.importWatcher = new FileSystemWatcher();
            this.importWatcher.Path = ProcessHelper.ImportFileListFolder;
            this.importWatcher.NotifyFilter = NotifyFilters.LastWrite;
            this.importWatcher.Changed += new FileSystemEventHandler(this.OnImportFolderContentHasChanged);
            this.importWatcher.EnableRaisingEvents = true;

            //-----------------------------------------------------------------
            // Setup the ToolBox (aka Accordion)
            //
            this.toolBox.Add("ACCOUNTS", "AccountsSelector", this.accountsControl);
            this.toolBox.Add("CATEGORIES", "CategoriesSelector", this.categoriesControl, true);
            this.toolBox.Add("PAYEES", "PayeesSelector", this.payeesControl, true);
            this.toolBox.Add("SECURITIES", "SecuritiesSelector", this.securitiesControl, true);

            this.OnUpdateRentalTab();

            this.toolBox.Expanded += new RoutedEventHandler(this.OnToolBoxItemsExpanded);
            this.toolBox.FilterUpdated += new Accordion.FilterEventHandler(this.OnToolBoxFilterUpdated);

            Keyboard.AddGotKeyboardFocusHandler(this, new KeyboardFocusChangedEventHandler(this.OnKeyboardFocusChanged));

            //---------------------------------------------------------------
            // Setup the Graph area
            //
            this.PieChartExpenses.SelectionChanged += new EventHandler(this.PieChartSelectionChanged);
            this.PieChartIncomes.SelectionChanged += new EventHandler(this.PieChartSelectionChanged);

            //-----------------------------------------------------------------
            // Setup the Loan area
            //
            //this.LoanChart.MyMoney = this.myMoney;

            // Setup the HistoryChart
            this.HistoryChart.SelectionChanged += new EventHandler(this.HistoryChart_SelectionChanged);

            //-----------------------------------------------------------------
            // Transaction Graph
            //
            this.TransactionGraph.MouseDown += new MouseButtonEventHandler(this.OnGraphMouseDown);

            //-----------------------------------------------------------------
            // Main context setup
            //
            this.DataContext = this.myMoney;
            DataContextChanged += new DependencyPropertyChangedEventHandler(this.OnDataContextChanged);

            this.TransactionView.QuickFilterChanged += new EventHandler(this.TransactionView_QuickFilterChanged);

            this.ButtonShowUpdateInfo.Visibility = System.Windows.Visibility.Collapsed;

            Loaded += new RoutedEventHandler(this.OnMainWindowLoaded);

            //----------------------------------------------------------------------
            // Download tab
            this.OfxDownloadControl.SelectionChanged += this.OfxDownloadControl_SelectionChanged;
            this.TabDownload.Visibility = System.Windows.Visibility.Hidden;

            //----------------------------------------------------------------------
            // Output Window
            this.TabOutput.Visibility = System.Windows.Visibility.Collapsed;
            this.AddHandler(OutputPane.ShowOutputEvent, new RoutedEventHandler(this.OnShowOutputWindow));
            this.AddHandler(OutputPane.HideOutputEvent, new RoutedEventHandler(this.OnHideOutputWindow));

            this.recentFilesMenu = new RecentFilesMenu(this.MenuRecentFiles);
            this.recentFilesMenu.SetFiles(settings.RecentFiles);
            this.recentFilesMenu.RecentFileSelected += this.OnRecentFileSelected;

            this.TransactionGraph.ServiceProvider = this;
            this.AppSettingsPanel.Closed += this.OnAppSettingsPanelClosed;
            this.ApplyDisplayCurrency();

            TabItem item = this.TabDownload;
            DownloadControl dc = item.Content as DownloadControl;
            this.ofxController = new OfxDownloadController(dc);

        }

        private void OnExchangeRateError(object sender, Exception e)
        {
            this.ShowMessage("fastFOREX error: " + e.Message);
        }

        private void OnSettingsChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            Settings settings = (Settings)sender;
            switch (e.PropertyName)
            {
                case "Theme":
                    this.OnThemeChanged(this.settings.Theme);
                    break;
                case "FastForexKey":
                    this.UpdateCurrencyRates();
                    break;
            }
        }

        // Lookup the users App default display currency, or else fall back to currency of "USD"
        private void ApplyDisplayCurrency()
        {
            this.myMoney.Currencies.DefaultCurrency = this.myMoney.Currencies.FindCurrencyOrDefault(this.databaseSettings.DisplayCurrency);
            this.myMoney.Accounts.OnDefaultCurrencyChanged();
        }

        private void DatabaseSettings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            DatabaseSettings settings = (DatabaseSettings)sender;
            switch (e.PropertyName)
            {
                case "RentalManagement":
                    this.UpdateRentalManagement();
                    this.OnUpdateRentalTab(); // in case tab needs to be added back.
                    break;
                case "FiscalYearStart":
                    this.HistoryChart.FiscalYearStart = settings.FiscalYearStart;
                    break;
                case "DisplayCurrency":
                    this.ApplyDisplayCurrency();
                    this.GenerateReport(this.currentReport);
                    break;
                case "ShowCurrency":
                    this.ApplyDisplayCurrency();
                    break;
            }

            // save right away, but decoulpled from UI thread.
            this.delayedActions.StartDelayedAction("SaveDatabaseSettings", () =>
            {
                try
                {
                    this.databaseSettings.Save();
                }
                catch (Exception ex)
                {
                    this.log.Error("Error saving updated database settings", ex);
                    MessageBoxEx.Show("Error saving updated database settings: " + ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }, TimeSpan.FromSeconds(1));
        }


        private void UpdateRentalManagement()
        {
            if (this.databaseSettings.RentalManagement)
            {
                //-----------------------------------------------------------------
                // RENTAL CONTROL
                if (this.rentsControl == null)
                {
                    this.rentsControl = new RentsControl();
                    this.rentsControl.TabIndex = 5;
                    this.rentsControl.Name = "RentsControl";
                    this.rentsControl.SelectionChanged += new EventHandler(this.OnSelectionChangeFor_Rents);
                }
                this.rentsControl.MyMoney = this.myMoney;
            }
            else
            {
                this.rentsControl = null;
            }
        }

        private void OnUpdateRentalTab()
        {
            const string rentals = "RENTALS";

            if (this.rentsControl != null)
            {
                if (!this.toolBox.ContainsTab(rentals))
                {
                    this.toolBox.Add(rentals, "RentsSelector", this.rentsControl);
                }
            }
            else
            {
                if (this.toolBox.ContainsTab(rentals))
                {
                    this.toolBox.RemoveTab(rentals);
                }
            }
        }

        private void OnStockQuoteHistoryAvailable(object sender, StockQuoteHistory history)
        {
            Security s = this.myMoney.Securities.FindSymbol(history.Symbol, false);
            if (s != null && history.History.Count > 0)
            {
                StockQuote quote = history.History[^1];
                if (quote.Date > s.PriceDate)
                {
                    this.myMoney.BeginUpdate(this);
                    try
                    {
                        s.LastPrice = s.Price;
                        s.Price = quote.Close;
                        s.PriceDate = quote.Date;
                        this.delayedActions.StartDelayedAction("updateBalance", this.UpdateBalance, TimeSpan.FromSeconds(1));
                    }
                    finally
                    {
                        this.myMoney.EndUpdate();
                    }
                }
            }
            if (this.TransactionView.ActiveSecurity != null && this.TransactionView.ActiveSecurity.Symbol == history.Symbol)
            {
                this.StockGraph.Generator = new SecurityGraphGenerator(history, this.TransactionView.ActiveSecurity);
            }
            if (this.CurrentView is SecuritiesView view && view.SelectedRow is Security t && s == t )
            {
                this.StockGraph.Generator = new SecurityGraphGenerator(history, this.TransactionView.ActiveSecurity);
            }
            if (this.TabStock.IsSelected && this.StockGraph.Generator is SecurityGraphGenerator sgen && sgen.security == s)
            {
                this.StockGraph.Generator = new SecurityGraphGenerator(history, this.TransactionView.ActiveSecurity);
            }
        }

        private async void UpdateBalance()
        {
            this.myMoney.BeginUpdate(this);
            try
            {
                CostBasisCalculator calculator = new CostBasisCalculator(this.myMoney, DateTime.Now);
                foreach (Account a in this.myMoney.Accounts.GetAccounts())
                {
                    if (a.Type != AccountType.Loan)
                    {
                        await this.myMoney.Rebalance(calculator, a);
                    }
                }
            }
            finally
            {
                this.myMoney.EndUpdate();
            }
        }

        private void OnRecentFileSelected(object sender, RecentFileEventArgs e)
        {
            if (!this.SaveIfDirty())
            {
                return;
            }

            Settings.TheSettings.Database = e.FileName;
            this.BeginLoadDatabase();
        }

        private void OfxDownloadControl_SelectionChanged(object sender, DownloadControlSelectionChangedEventArgs e)
        {
            IViewNavigator navigator = this;
            var data = e.Data;
            if (data != null && data.Added != null && data.Added.Count > 0)
            {
                navigator.ViewTransactions(data.Added);
            }
        }

        private void OnShowOutputWindow(object sender, RoutedEventArgs e)
        {
            this.ShowOutputWindow();
        }

        private void ShowOutputWindow()
        {
            if (this.TabOutput.Visibility != System.Windows.Visibility.Visible)
            {
                this.TabOutput.Visibility = System.Windows.Visibility.Visible;
                this.TabForGraphs.SelectedItem = this.TabOutput;
            }
        }

        private void OnHideOutputWindow(object sender, RoutedEventArgs e)
        {
            this.HideOutputWindow();
        }

        private void HideOutputWindow()
        {
            this.TabOutput.Visibility = System.Windows.Visibility.Collapsed;
            this.TabForGraphs.SelectedItem = this.TabTrends;
        }

        private void ClearOutput()
        {
            this.OutputView.Clear();
            this.HideOutputWindow();
        }

        private void OnCloseOutputWindow(object sender, RoutedEventArgs e)
        {
            this.OnHideOutputWindow(sender, e);
        }

        private void OnMainWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (clipboardMonitor == null)
            {
                clipboardMonitor = new ClipboardMonitor(this, true);
                clipboardMonitor.ClipboardUpdate += this.OnClipboardChanged;
            }
#if PerformanceBlocks
            using var block = PerformanceBlock.Create(ComponentId.Money, CategoryId.View, MeasurementId.Loaded);
#endif
            if (!string.IsNullOrEmpty(this.newDatabaseName))
            {
                // This only happens during testing when we launch the app with the "-nd" command line option.
                this.CreateNewDatabase(this.newDatabaseName);
            }
            else if (!this.emptyWindow)
            {
                // windows 11 has a weird behavior where main window does not appear before the 
                // Open Database dialog unless we do this delay here.
                this.delayedActions.StartDelayedAction("loaddata", this.BeginLoadDatabase, TimeSpan.FromMilliseconds(1));
            }
        }

        private void OnClipboardChanged(object sender, EventArgs e)
        {
            this.delayedActions.StartDelayedAction("UpdateClipboard", () =>
            {
                if (!this.closed)
                {
                    this.TransactionView.OnClipboardChanged();
                }
            }, TimeSpan.FromSeconds(0.1));
        }

        private void TransactionView_QuickFilterChanged(object sender, EventArgs e)
        {
            this.SetChartsDirty();
        }

        private void StopTracking()
        {
            using (this.tracker)
            {
                if (this.tracker != null)
                {
                    this.tracker.DirtyChanged -= this.OnDirtyChanged;
                }
                this.tracker = null;
            }
            this.attachmentManager.Stop();
            this.statementManager.Stop();
            if (this.myMoney != null)
            {
                this.myMoney.Changed -= new EventHandler<ChangeEventArgs>(this.OnChangedUI);
            }
        }

        private void StartTracking()
        {
            this.tracker = new ChangeTracker(this.myMoney, this);
            this.tracker.DirtyChanged += new EventHandler(this.OnDirtyChanged);
            this.attachmentManager.AttachmentDirectory = this.settings.AttachmentDirectory;
            this.attachmentManager.Start();
            this.statementManager.StatementsDirectory = this.settings.StatementsDirectory;
            this.statementManager.Start();
            this.myMoney.Changed -= new EventHandler<ChangeEventArgs>(this.OnChangedUI);
            this.myMoney.Changed += new EventHandler<ChangeEventArgs>(this.OnChangedUI);
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            MyMoney money = (MyMoney)e.NewValue;
            if (money != this.myMoney)
            {
                this.StopTracking();

                this.myMoney = money;

                if (this.quotes != null)
                {
                    this.CleanupStockQuoteManager();
                }
                this.UpdateRentalManagement();
                this.UpdateCaption(null);

                this.myMoney.BeginUpdate(this);
                try
                {
                    if (this.database != null)
                    {
                        string path = this.database.DatabasePath;
                        this.SetupOnlineServices(money);
                        money.SetStockQuoteCache(this.cache);
                        OfxRequest.OfxLogPath = Path.Combine(Path.GetDirectoryName(path), "Logs");
                    }

                    this.accountsControl.MyMoney = this.myMoney;
                    this.categoriesControl.MyMoney = this.myMoney;
                    this.payeesControl.MyMoney = this.myMoney;
                    this.securitiesControl.MyMoney = this.myMoney;

                    this.attachmentManager.Stop();
                    this.attachmentManager = new AttachmentManager(this.myMoney);
                    this.attachmentManager.AttachmentDirectory = this.settings.AttachmentDirectory;

                    this.statementManager.Stop();
                    this.statementManager = new StatementManager(this.myMoney);
                    this.statementManager.StatementsDirectory = this.settings.StatementsDirectory;

                }
                finally
                {
                    this.myMoney.EndUpdate();
                }

                this.Cursor = Cursors.Arrow;

                var view = this.SetCurrentView<TransactionsView>();

                // try again to restore the selected account/payee, whatever, since we now have loaded data to play with
                ViewState state = this.settings.GetViewState(view.GetType());
                if (state != null)
                {
                    view.ViewState = state;
                }

                if (view.ActiveAccount != null)
                {
                    this.accountsControl.SelectedAccount = this.TransactionView.ActiveAccount;
                }

                if (this.myMoney.Accounts.Count == 0)
                {
                    // make sure we clear out current view (this is necessary if you go from a loaded database
                    // to a new empty one with no accounts yet).
                    this.ViewTransactions(new Transaction[0]);
                }

                GraphState graphState = this.settings.GraphState;
                if (graphState != null)
                {
                    this.SetGraphState(graphState);
                }

                if (this.exchangeRates != null)
                {
                    this.exchangeRates.MyMoney = money;
                }

                this.ClearOutput();
                this.ClearOfxDownloads();

                if (this.settings.LastStockRequest != DateTime.Today && this.quotes != null)
                {
                    this.quotes.UpdateQuotes();
                }

                if (this.exchangeRates != null && this.exchangeRates.NeedsUpdate)
                {
                    this.UpdateCurrencyRates();
                }

                this.ShowNetWorth();

                this.UpdateCategoryColors();

                this.SetChartsDirty();

                this.HideBalancePanel(false, false);

                this.Dispatcher.BeginInvoke(new Action(this.AfterLoadChecks), DispatcherPriority.Background);
            }
        }

        private void UpdateCurrencyRates()
        {
            if (!this.closed && this.exchangeRates != null)
            {
                this.delayedActions.CancelDelayedAction("updateRates");
                try
                {
                    this.exchangeRates.UpdateRates();
                } 
                catch (Exception ex)
                {
                    this.ShowMessageUIThread(ex.Message);
                }
                // And do it again tomorrow - just in case the app stays open this long.
                TimeSpan nextUpdate = DateTime.Today.AddDays(1) - DateTime.Now + TimeSpan.FromMinutes(1);
                this.delayedActions.StartDelayedAction("updateRates", this.UpdateCurrencyRates, nextUpdate);
            }
        }

        private void SetupOnlineServices(MyMoney money)
        {
            var stockQuotes = this.GetStockQuotePath();
            if (this.quotes != null)
            {
                this.quotes.DownloadComplete -= this.OnStockDownloadComplete;
                this.quotes.HistoryAvailable -= this.OnStockQuoteHistoryAvailable;
            }
            this.quotes = new StockQuoteManager(this, this.settings.StockServiceSettings, stockQuotes);
            this.quotes.DownloadComplete += this.OnStockDownloadComplete;
            this.quotes.HistoryAvailable += this.OnStockQuoteHistoryAvailable;
            this.cache = new StockQuoteCache(money, this.quotes.DownloadLog);

            var exchangeRateSettings = this.FindExchangeRateSettings();
            if (exchangeRateSettings != null)
            {
                this.exchangeRates = new ExchangeRateService(exchangeRateSettings, stockQuotes, this);
            }
        }

        private OnlineServiceSettings FindExchangeRateSettings()
        {
            // Search the this.settings.StockServiceSettings list for an exchange rate service
            foreach (var s in this.settings.StockServiceSettings)
            {
                if (ExchangeRateService.IsMySettings(s))
                {
                    return s;
                }
            }
            return null;
        }

        private string GetStockQuotePath()
        {
            string path = this.database?.DatabasePath;
            return string.IsNullOrEmpty(path) ? null : Path.Combine(Path.GetDirectoryName(path), "StockQuotes");
        }

        private string GetReportPath()
        {
            string path = this.database?.DatabasePath;
            return string.IsNullOrEmpty(path) ? null : Path.Combine(Path.GetDirectoryName(path), "Reports");
        }

        private void ClearOfxDownloads()
        {
            this.ofxController.Cancel();
            this.HideDownloadTab();
        }

        private async void AfterLoadChecks()
        {
            this.myMoney.BeginUpdate(this);
            try
            {
                // remove dangling transactions.
                foreach (Transaction t in this.myMoney.Transactions)
                {
                    if (t.Account == null)
                    {
                        this.myMoney.Transactions.Remove(t);
                    }
                }

                CostBasisCalculator calculator = new CostBasisCalculator(this.myMoney, DateTime.Now);

                // This can be done on the background thread before we wire up 
                // all the event handlers (for improved performance).
                foreach (Account a in this.myMoney.Accounts.GetAccounts())
                {
                    if (a.Type != AccountType.Loan)
                    {
                        await this.myMoney.Rebalance(calculator, a);
                    }
                }

                this.myMoney.CheckSecurities();

                this.myMoney.TransactionExtras.MigrateTaxYears(this.myMoney, this.databaseSettings.FiscalYearStart);
            }
            finally
            {
                this.myMoney.EndUpdate();
            }

            this.SetDirty(false);

            // one last thing (this can take over the "current view" so it comes last).
            this.TransactionView.CheckTransfers();

            this.CheckLastVersion();

            this.StartTracking();
        }

        private void OnStockDownloadComplete(object sender, EventArgs e)
        {
            this.settings.LastStockRequest = DateTime.Today;
        }

        private void CategoriesControl_SelectedTransactionChanged(object sender, EventArgs e)
        {
            // This happens when there is an error budgeting a transaction, so we want to display the transaction so it can be fixed.
            this.TransactionView.ViewTransactions(this.categoriesControl.SelectedTransactions);
        }

        private void OnToolBoxFilterUpdated(object sender, string filter)
        {
            if (sender is CategoriesControl)
            {
                this.categoriesControl.Filter(filter);
            }

            if (sender is PayeesControl)
            {
                this.payeesControl.Filter(filter);
            }

            if (sender is SecuritiesControl)
            {
                this.securitiesControl.Filter(filter);
            }

        }

        #endregion

        #region Command Line

        private bool emptyWindow;
        private string newDatabaseName;
        private bool noSettings;

        private void ParseCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 1, n = args.Length; i < n; i++)
            {
                string arg = args[i];
                if (arg[0] == '-' || arg[0] == '/')
                {
                    switch (arg.Substring(1).TrimStart('-').ToLowerInvariant())
                    {
                        case "?":
                        case "h":
                        case "help":
                            this.ShowUsage();
                            Application.Current.Shutdown();
                            break;
                        case "n":
                            this.emptyWindow = true;
                            break;
                        case "nd":
                            if (i + 1 < n)
                            {
                                this.newDatabaseName = args[++i];
                            }
                            break;
                        case "nosettings":
                            this.noSettings = true;
                            break;
                    }
                }

                // are we asked to open a database file?
                {
                    string possibleFilename = arg.Trim('"');
                    if (possibleFilename.EndsWith(".mymoney.db", StringComparison.OrdinalIgnoreCase) ||
                        possibleFilename.EndsWith(".mmdb", StringComparison.OrdinalIgnoreCase) ||
                        possibleFilename.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                        possibleFilename.EndsWith(".bxml", StringComparison.OrdinalIgnoreCase))
                    {
                        Settings.TheSettings.Database = possibleFilename;
                    }
                }
            }
        }

        private void ShowUsage()
        {
            MessageBoxEx.Show(@"Usage MyMoney.exe [options]

/n        Open empty window with no pre loaded database
/nd <name> Open new database with given name.  If name ends with '.myMoney.sdf' a CE database is created
*.ofx     Import the given ofx files
*.qif     Import the given qif files
/h        Show this help page", "Command Line Help", MessageBoxButton.OK, MessageBoxImage.None);
        }

        private void OnCommandViewLogs(object sender, ExecutedRoutedEventArgs e)
        {
            NativeMethods.ShellExecute(IntPtr.Zero, "Open", log.LogPath, "", "", NativeMethods.SW_SHOWNORMAL);
        }
        #endregion

        #region Toolbox Selection change events

        /// <summary>
        /// When one of the item in the accordion gets expanded this event will get fired
        /// so that we can switch the Transaction view to match the toolbox content that was selected
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void OnToolBoxItemsExpanded(object sender, RoutedEventArgs e)
        {
            if (this.viewStateChanging != null)
            {
                // then this is a result of OnAfterViewStateChanged, and is not appropriate
                // to kick off another selection change since we typically already just
                // called TransactionView.View*() method.
                return;
            }

            if (sender is AccountsControl)
            {
                this.OnSelectionChangeFor_Account(sender, e);
            }

            if (sender is PayeesControl)
            {
                this.OnSelectionChangeFor_Payees(sender, e);
            }

            if (sender is SecuritiesControl)
            {
                this.OnSelectionChangeFor_Securities(sender, e);
            }

            if (sender is CategoriesControl)
            {
                this.OnSelectionChangeFor_Categories(sender, e);
            }

            if (sender is RentsControl)
            {
                this.OnSelectionChangeFor_Rents(sender, e);
            }
        }

#if DEBUG
        private int lastHandlerCount;
#endif

        private void OnSelectionChangeFor_Account(object sender, EventArgs e)
        {
            if (this.viewStateChanging != null)
            {
                return;
            }
#if DEBUG
            var count = this.myMoney.TotalChangeListenerCount;
            if (count != this.lastHandlerCount)
            {
                this.lastHandlerCount = count;
            }
#endif

            //-----------------------------------------------------------------
            // Look for Accounts
            //
            Account a = this.accountsControl.SelectedAccount;

            if (a != null)
            {
                if (a.Type == AccountType.Loan)
                {
                    this.SaveViewStateOfCurrentView();
                    LoansView view = this.SetCurrentView<LoansView>();
                    view.AccountSelected = a;
                    this.TrackSelectionChanges();
                }
                else
                {
                    TransactionsView view = this.TransactionView;
                    view.ViewTransactionsForSingleAccount(a, TransactionSelection.Last, -1);
                    this.TrackSelectionChanges();
                }

                return;
            }

        }

        private void OnSelectionChangeFor_Categories(object sender, EventArgs e)
        {
            if (this.viewStateChanging != null)
            {
                return;
            }
            Category c = this.categoriesControl.Selected;
            if (c != null)
            {
                this.ViewTransactionsByCategory(c);
            }
        }

        private void OnSelectionChangeFor_CategoryGroup(object sender, EventArgs e)
        {
            if (this.viewStateChanging != null)
            {
                return;
            }
            CategoryGroup g = this.categoriesControl.SelectedGroup;
            if (g != null)
            {
                this.ViewTransactionsByCategoryGroup(g);
            }
        }

        private void ViewTransactionsByCategory(Category c, long selectedId = -1)
        {
            TransactionsView view = this.TransactionView;
            view.ViewTransactionsForCategory(c, selectedId);
            this.TrackSelectionChanges();
        }

        private void ViewTransactionsByCategoryGroup(CategoryGroup g)
        {
            TransactionsView view = this.TransactionView;
            List<Transaction> total = new List<Data.Transaction>();
            foreach (Category c in g.Subcategories)
            {
                IList<Transaction> transactions = this.myMoney.Transactions.GetTransactionsByCategory(c,
                    new Predicate<Transaction>((t) => { return true; }));
                total.AddRange(transactions);
            }

            total.Sort(Transactions.SortByDate);
            //view.ViewTransactionsForCategory(new Data.Category() { Name = g.Name }, total);
            view.ViewTransactions(total);
            this.TrackSelectionChanges();
        }

        private void ViewTransactionsByPayee(Payee p, long selectedRowId = -1)
        {
            TransactionsView view = this.TransactionView;
            view.ViewTransactionsForPayee(p, view.SelectedRowId);
            this.TrackSelectionChanges();
        }

        private void OnSelectionChangeFor_Payees(object sender, EventArgs e)
        {
            Payee p = this.payeesControl.Selected;
            if (p != null)
            {
                TransactionsView view = this.TransactionView;
                this.ViewTransactionsByPayee(this.payeesControl.Selected, view.SelectedRowId);
            }
        }

        private void OnSelectionChangeFor_Securities(object sender, EventArgs e)
        {
            Security s = this.securitiesControl.Selected;
            if (s != null)
            {
                this.ViewTransactionsBySecurity(s);
            }
        }

        public void ViewTransactionsBySecurity(Security security)
        {
            if (security != null)
            {
                TransactionsView view = this.TransactionView;
                view.ViewTransactionsForSecurity(security, view.SelectedRowId);
                this.TrackSelectionChanges();
            }
        }

        private void OnSelectionChangeFor_Rents(object sender, EventArgs e)
        {
            if (this.rentsControl == null)
            {
                return;
            }
            object currentlySelected = this.rentsControl.Selected;

            if (currentlySelected is RentBuilding)
            {
                this.SaveViewStateOfCurrentView();
                RentSummaryView summary = this.SetCurrentView<RentSummaryView>();
                summary.SetViewToRentBuilding(currentlySelected as RentBuilding);
            }
            else if (currentlySelected is RentalBuildingSingleYear)
            {
                this.SaveViewStateOfCurrentView();
                RentSummaryView summary = this.SetCurrentView<RentSummaryView>();
                summary.SetViewToRentalBuildingSingleYear(currentlySelected as RentalBuildingSingleYear);
            }
            else if (currentlySelected is RentalBuildingSingleYearSingleDepartment)
            {
                this.SaveViewStateOfCurrentView();
                TransactionsView view = this.TransactionView;
                view.ViewTransactionRentalBuildingSingleYearDepartment(currentlySelected as RentalBuildingSingleYearSingleDepartment);
            }

            this.SetChartsDirty();

            this.TrackSelectionChanges();
        }

        private void SetChartsDirty()
        {
            this.delayedActions.StartDelayedAction("updateCharts", this.TryUpdateCharts, TimeSpan.FromMilliseconds(10));
        }

        private void TryUpdateCharts()
        {
            if (!this.myMoney.IsUpdating)
            {
                this.UpdateCharts();
            }
            else
            {
                this.SetChartsDirty();
            }
        }

        #endregion

        #region View Management


        public IView CurrentView
        {
            get { return this.EditingZone.Content as IView; }
            set { this.EditingZone.Content = value; }
        }

        private readonly Dictionary<Type, IView> cacheViews = new Dictionary<Type, IView>();

        /// <summary>
        /// Get or create a single instance of any IView implementation
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        private T GetOrCreateView<T>() where T : IView
        {
            if (this.cacheViews.ContainsKey(typeof(T)) == false)
            {
                //
                // This is the first time that we see this type of view implementation
                // lets create the only instance needed
                object newInstance = Activator.CreateInstance(typeof(T));

                // If this view derives from IView the we need to hookup some event listeners
                IView iView = newInstance as IView;
                if (iView != null)
                {

                    iView.ServiceProvider = this;
                    iView.BeforeViewStateChanged += new EventHandler(this.OnBeforeViewStateChanged);
                    iView.AfterViewStateChanged += new EventHandler<AfterViewStateChangedEventArgs>(this.OnAfterViewStateChanged);
                    iView.Money = this.myMoney;

                    ViewState state = this.settings.GetViewState(typeof(T));
                    if (state != null)
                    {
                        iView.ViewState = state;
                    }
                    else
                    {
                        XmlElement stateNode = this.settings.GetViewStateNode(typeof(T));
                        if (stateNode != null)
                        {
                            try
                            {
                                XmlElement inner = null;
                                foreach (var node in stateNode.ChildNodes)
                                {
                                    if (node is XmlElement e)
                                    {
                                        inner = e;
                                        break;
                                    }
                                }
                                if (inner != null) { 
                                    ViewState newState = iView.DeserializeViewState(new XmlNodeReader(inner));
                                    iView.ViewState = newState;
                                    this.settings.SetViewState(typeof(T), newState);
                                }
                            } 
                            catch (Exception ex)
                            {
                                Debug.WriteLine(ex.Message);
                            }
                        }
                    }
                    // Cache the new singleton instance
                    this.cacheViews.Add(typeof(T), iView);
                }
                else
                {
                    MessageBoxEx.Show("Internal error");
                }

                if (iView is FlowDocumentView flow)
                {
                    flow.ReportCreated -= this.OnReportCreated;
                    flow.ReportCreated += this.OnReportCreated;
                    flow.Closed -= new EventHandler(this.OnFlowDocumentViewClosed);
                    flow.Closed += new EventHandler(this.OnFlowDocumentViewClosed);
                }
            }

            IView o = this.cacheViews[typeof(T)];

            return (T)o;
        }

        /// <summary>
        /// Gets or Creates a single view and makes it the current active view
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="saveState">Whether to fire OnBeforeViewStateChanged event</param>
        /// <returns></returns>
        private T SetCurrentView<T>() where T : IView
        {
            IView newView = this.GetOrCreateView<T>();
            newView.Money = this.myMoney;
            this.CurrentView = newView;
            this.CurrentView.ActivateView();
            return (T)this.CurrentView;
        }


        /// <summary>
        /// Helper method for partying on the popular transaction view
        /// </summary>
        private TransactionsView TransactionView
        {
            get
            {
                var result = this.GetOrCreateView<TransactionsView>();
                result.ViewModelChanged -= this.OnTransactionViewModelChanged;
                result.ViewModelChanged += this.OnTransactionViewModelChanged;
                return result;
            }
        }

        private void OnTransactionViewModelChanged(object sender, EventArgs e)
        {
            this.SetChartsDirty();
        }

        #endregion

        #region Mouse & Keyboard Handling

        private IClipboardClient GetClipboardClient(IInputElement f)
        {
            if (f == null)
            {
                return null;
            }

            if (f is TextBox box)
            {
                // text edit mode, so disable row level copy/paste command.
                return new TextBoxClipboardClient(box);
            }
            if (f is ComboBox combo)
            {
                // text edit mode, so disable row level copy/paste command.
                return new ComboBoxClipboardClient(combo);
            }
            else if (f is RichTextBox rbox)
            {
                return new RichTextBoxClipboardClient(rbox);
            }
            else if (f is IClipboardClient client)
            {
                return client;
            }
            else if (f == this.TransactionGraph)
            {
                // todo: do we want to be able to copy stuff from this graph?
                // currentFocus = this.TransactionGraph;
                return null;
            }
            else
            {
                try
                {
                    DependencyObject d = f as DependencyObject;
                    while (d != null)
                    {
                        if (d is IClipboardClient c)
                        {
                            return c;
                        }
                        else if (d is FlowDocumentView view)
                        {
                            return new FlowDocumentViewClipboardClient(view);
                        }
                        else if (d is Inline inline)
                        {
                            d = inline.Parent;
                        }
                        else
                        {
                            d = VisualTreeHelper.GetParent(d);
                        }
                    }
                } 
                catch (Exception)
                {
                    // broken UI heirarchy?
                }
            }
            return null;
        }

        private void OnKeyboardFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
        {
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            bool alt = Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt);
            bool altLeft = alt && e.SystemKey == Key.Left;
            bool altRight = alt && e.SystemKey == Key.Right;


            if (e.Key == Key.BrowserBack || altLeft)
            {
                if (this.navigator.CanUndo)
                {
                    this.Back();
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.BrowserForward || altRight)
            {
                if (this.navigator.CanRedo)
                {
                    this.Forward();
                    e.Handled = true;
                }
            }

            base.OnPreviewKeyDown(e);
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            if (e.XButton1 == MouseButtonState.Pressed)
            {
                if (this.navigator.CanUndo)
                {
                    this.Back();
                }
            }
            else if (e.XButton2 == MouseButtonState.Pressed)
            {
                if (this.navigator.CanUndo)
                {
                    this.Forward();
                }
            }
            else
            {
                var pos = e.GetPosition(this.AppSettingsPanel);
                if (pos.X < 0 || pos.Y < 0)
                {
                    this.AppSettingsPanel.Visibility = Visibility.Collapsed;
                }
            }
            base.OnPreviewMouseDown(e);
        }



        #endregion

        #region Navigation History

        private void Back()
        {
            if (this.navigator.Current == null)
            {
                // Current == null just means we are at the front of the back/forward history (there is nothing to go forwards to).
                if (this.SaveViewStateOfCurrentView())
                {
                    // save current state so we can come back here if user press FORWARD button
                    this.navigator.Undo();               // undo the state we just pushed on the stack
                }
            }

            var cmd = this.navigator.Undo();
            if (cmd != null)
            {
                cmd.Undo();
            }
        }

        private void Forward()
        {
            this.navigator.Redo();
        }


        private void OnCommandBackCanExecute(object sender, CanExecuteRoutedEventArgs e)
        {
            e.CanExecute = this.navigator.CanUndo;
            e.Handled = true;
        }

        private void OnCommandBackExecute(object sender, ExecutedRoutedEventArgs e)
        {
            this.Back();
        }

        private void CommandBinding_CanExecute(object sender, CanExecuteRoutedEventArgs e)
        {
            e.CanExecute = this.navigator.CanRedo;
            e.Handled = true;
        }

        private void CommandBinding_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            this.Forward();
        }

        #region IViewNavigation


        /// <summary>
        /// Implement the "Navigate To" for switching to a Transaction view 
        /// </summary>
        /// <param name="transaction"></param>
        public void NavigateToTransaction(Transaction transaction)
        {
            UiDispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        TransactionsView transactionView = this.TransactionView;
                        if (transactionView != null)
                        {
                            transactionView.ViewTransactionsForSingleAccount(transaction.Account, TransactionSelection.Specific, transaction.Id);
                        }
                    }));
        }

        public void ViewTransactions(IEnumerable<Transaction> list)
        {
            UiDispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (!(this.CurrentView is TransactionsView))
                    {
                        // this might be a report that we want to get back to.
                        if (this.SaveViewStateOfCurrentView())
                        {
                            this.ignoreViewChangeCount++;
                        }
                    }
                    TransactionsView view = this.TransactionView;
                    view.ViewTransactions(list);
                }));
        }

        public void NavigateToSecurity(Security security)
        {
            this.Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    SecuritiesView view = this.ViewSecurities();
                    if (view != null)
                    {
                        view.GotoSecurity(security);
                    }
                }));
        }

        #endregion

        #endregion

        #region Initialization

        protected override void OnInitialized(EventArgs e)
        {
            base.OnInitialized(e);

            this.LoadConfig();

            this.TransactionView.QueryPanel.IsVisibleChanged += new DependencyPropertyChangedEventHandler(this.OnQueryPanelIsVisibleChanged);

            TempFilesManager.Initialize();
        }

        public bool HasDatabase { get { return this.database != null || this.isLoading; } }

        private void OnThemeChanged(string themeToApply)
        {
            Debug.Assert(OperatingSystem.IsWindows());
            if (themeToApply == "Dark")
            {
                ModernWpf.ThemeManager.Current.ApplicationTheme = ModernWpf.ApplicationTheme.Dark;
                AppTheme.Instance.SetTheme("Themes/Dark.xaml");
            }
            else
            {
                ModernWpf.ThemeManager.Current.ApplicationTheme = ModernWpf.ApplicationTheme.Light;
                AppTheme.Instance.SetTheme("Themes/Light.xaml");
            }
        }

        private void LoadConfig()
        {
            if (!File.Exists(this.settings.ConfigFile) || this.noSettings)
            {
                Rect bounds = SystemParameters.WorkArea;
                if (bounds.Width != 0 && bounds.Height != 0)
                {
                    this.Top = bounds.Top;
                    this.Left = bounds.Left;
                    this.Width = bounds.Width;
                    this.Height = bounds.Height;
                }
                this.TransactionView.ViewAllSplits = false;
                this.TransactionView.OneLineView = false;
            }
            else
            {
                if (this.settings.WindowSize.Width != 0 && this.settings.WindowSize.Height != 0)
                {
                    Point location = this.settings.WindowLocation;
                    this.Left = location.X;
                    this.Top = location.Y;

                    this.Width = this.settings.WindowSize.Width;
                    this.Height = this.settings.WindowSize.Height;
                }
                if (this.settings.ToolBoxWidth > 20)
                {
                    this.toolBox.Width = this.settings.ToolBoxWidth;
                    this.GridColumns.ColumnDefinitions[0].Width = new GridLength(this.settings.ToolBoxWidth);
                }
                if (this.settings.GraphHeight > 20)
                {
                    this.TransactionGraph.Height = this.settings.GraphHeight;
                }

                this.caption = this.settings.Database;
            }
        }

        private void SaveConfig()
        {
            Settings s = this.settings;
            if (this.TransactionView.QueryPanel != null)
            {
                this.settings.Query = this.TransactionView.QueryPanel.GetQuery();
            }
            s.WindowLocation = new Point((int)this.Left, (int)this.Top);
            s.WindowSize = new Size((int)this.Width, (int)this.Height);
            s.ToolBoxWidth = Convert.ToInt32(this.toolBox.Width);
            s.GraphHeight = (int)this.TransactionGraph.Height;
            s.DisplayClosedAccounts = this.accountsControl.DisplayClosedAccounts;
            s.RecentFiles = this.recentFilesMenu.ToArray();

            if (this.database != null)
            {
                s.Database = this.database.DatabasePath;
                s.UserId = this.database.UserId;
                s.Server = this.database.Server;
                s.BackupPath = this.database.BackupPath;
            }

            // save view state
            foreach (KeyValuePair<Type, IView> pair in this.cacheViews)
            {
                IView view = pair.Value;
                s.SetViewState(view.GetType(), view.ViewState);
            }

            s.GraphState = this.GetGraphState();
            ProcessHelper.CreateSettingsDirectory();
            if (!string.IsNullOrEmpty(s.ConfigFile))
            {
                try
                {
                    s.Save();
                }
                catch (Exception ex)
                {
                    this.log.Error("Error saving updated settings", ex);
                    MessageBoxEx.Show("Error saving updated settings: " + ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }


        public GraphState GetGraphState()
        {
            var tgraph = this.TransactionGraph;
            return tgraph.GetGraphState();
        }

        public void SetGraphState(GraphState state)
        {
            var tgraph = this.TransactionGraph;
            tgraph.SetGraphState(state);
        }

        private bool SaveViewStateOfCurrentView()
        {
            IView view = this.CurrentView;
            if (view != null)
            {
                var state = view.ViewState;
                if (state != null)
                {
                    this.navigator.Push(new ViewCommand(this, view, state));
                    return true;
                }
            }
            return false;
        }

        private class ViewCommand : Command
        {
            private readonly MainWindow window;
            private readonly ViewState state;
            private readonly IView view;

            public ViewState State { get { return this.state; } }
            public IView View { get { return this.view; } }

            public ViewCommand(MainWindow window, IView view, ViewState state)
            {
                this.window = window;
                this.view = view;
                this.state = state;
            }

            public override void Done()
            {
            }

            public override void Undo()
            {
                this.window.CurrentView = this.view;
                this.view.ViewState = this.state;
            }

            public override void Redo()
            {
                this.window.CurrentView = this.view;
                this.view.ViewState = this.state;
            }
        }


        #endregion

        #region Importing

        // the problem is file change events can generate many of these in a burst, so we need a timer to delay actual loading.
        private void OnImportFolderContentHasChanged(object sender, FileSystemEventArgs e)
        {
            this.delayedActions.StartDelayedAction("ImportFiles", this.LoadImportFiles, TimeSpan.FromMilliseconds(250));
        }

        // Could be on a background thread.
        private void LoadImportFiles()
        {
            try
            {
                var filename = ImportFileListPath;
                if (File.Exists(filename))
                {
                    XDocument doc = XDocument.Load(filename);
                    File.Delete(filename);
                    List<string> qifFiles = new List<string>();
                    List<string> ofxFiles = new List<string>();
                    foreach (var e in doc.Root.Elements())
                    {
                        var path = (string)e.Attribute("Path");
                        if (File.Exists(path))
                        {
                            if (ProcessHelper.IsFileQIF(path))
                            {
                                if (!qifFiles.Contains(path))
                                {
                                    qifFiles.Add(path);
                                }
                            }
                            else if (ProcessHelper.IsFileOFX(path))
                            {
                                if (!ofxFiles.Contains(path))
                                {
                                    ofxFiles.Add(path);
                                }
                            }
                        }
                    }
                    if (ofxFiles.Count > 0)
                    {
                        this.delayedActions.StartDelayedAction("ImportOfx", () => { this.ImportOfx(ofxFiles.ToArray()); }, TimeSpan.FromMilliseconds(1));
                    }

                    if (qifFiles.Count > 0)
                    {
                        this.delayedActions.StartDelayedAction("ImportQif", () => { this.ImportQif(qifFiles.ToArray()); }, TimeSpan.FromMilliseconds(1));
                    }
                }
            }
            catch (Exception ex)
            {
                this.log.Error("Error while importing", ex);
                MessageBoxEx.Show(ex.Message, "Error while attempting to import", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private int ImportQif(string[] files)
        {
            int total = 0;
            Cursor saved = this.Cursor;
            this.Cursor = Cursors.Wait;
            try
            {
                Account acct = null;
                int len = files.Length;
                this.ShowProgress(0, len, 0, null);
                for (int i = 0; i < len; i++)
                {
                    string file = files[i];
                    var prompt = string.Format("Please select the account that you want to import {0} into or click the Add New Account button at the bottom of this window:",
                        Path.GetFileName(file));
                    Account selected = AccountHelper.PickAccount(this.myMoney, null, prompt);
                    if (selected == null)
                    {
                        // user is cancelling!
                        break;
                    }
                    acct = selected;
                    this.ShowProgress(0, len, i, string.Format("Importing '{0}'", file));

                    try
                    {
                        int count;
                        TabItem item = this.ShowDownloadTab();
                        DownloadControl dc = item.Content as DownloadControl;
                        QifImporter importer = new QifImporter(dc, this.myMoney);
                        acct = importer.Import(selected, file, out count);
                        total += count;
                    }
                    catch (Exception ex)
                    {
                        this.log.Error("Import Error", ex);
                        MessageBoxEx.Show(ex.Message, "Import Error", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                    }
                }

                this.ShowProgress(0, len, -1, string.Format("Loaded {0} transactions", total));

                var view = this.TransactionView;
                if (view.CheckTransfers() && acct != null)
                {
                    view.ViewTransactionsForSingleAccount(acct, TransactionSelection.Last, -1);
                }
            }
            finally
            {
                this.Cursor = saved;
            }
            return total;
        }

        #endregion

        #region Caption

        private void UpdateCaption(string caption)
        {
            this.caption = caption;
            string database = this.database != null ? Path.GetFileName(this.database.DatabasePath) : string.Empty;
            if (caption != null)
            {
                if (database.Length > 0)
                {
                    database += " - ";
                }

                this.Title = database + caption;

                if (this.dirty)
                {
                    this.Title += "*";
                }
            }
            else
            {
                this.Title = database;
            }
        }

        #endregion

        #region Data

        private bool isLoading;

        private void BeginLoadDatabase()
        {
            this.Cursor = Cursors.Wait;
            try
            {
                this.ShowMessage("Loading data base...");

                try
                {
                    string path = this.settings.Database;
                    if (!string.IsNullOrEmpty(path) && !File.Exists(path))
                    {
                        MessageBoxEx.Show("Previous database no longer exists in " + path, "Database Moved", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    string name = ("" + path).Trim().ToLowerInvariant();
                    string password = null;
                    bool error = false;
                    try
                    {
                        password = DatabaseSecurity.LoadDatabasePassword(name);
                    }
                    catch
                    {
                        error = true;
                    }
                    if (error)
                    {
                        // hmmm, no password saved, so we need to prompt for one.
                        PasswordWindow pw = new PasswordWindow();
                        pw.UserName = Environment.GetEnvironmentVariable("USERNAME");
                        pw.Owner = Application.Current.MainWindow;
                        pw.Optional = true;
                        if (pw.ShowDialog() == true)
                        {
                            password = pw.PasswordConfirmation;
                        }
                        else
                        {
                            // don't open it then...
                            this.settings.Database = null;
                        }
                    }

                    if (!string.IsNullOrEmpty(this.settings.Database))
                    {
                        this.isLoading = true;
                        Task.Run(() => this.LoadDatabase(password));
                    }
                    else
                    {
                        this.NewDatabase();
                        this.StartTracking();
                        this.LoadImportFiles();
                    }
                }
                catch (Exception ex)
                {
                    this.log.Error("Error Loading Database", ex);
                    MessageBoxEx.Show(ex.Message, "Error Loading Database", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            finally
            {
                this.Cursor = Cursors.Arrow;
            }
        }

        // Background thread.
        private void LoadDatabase(object state)
        {
            string server = this.settings.Server;
            string database = this.settings.Database;
            string backuppath = this.settings.BackupPath;
            string userid = this.settings.UserId;
            string password = (string)state;

            if (string.IsNullOrWhiteSpace(database) == false)
            {
                UiDispatcher.BeginInvoke(new System.Action(() => { this.Cursor = Cursors.Wait; }));

                this.LoadDatabase(server, database, userid, password, backuppath);

                UiDispatcher.BeginInvoke(new System.Action(() => { this.Cursor = Cursors.Arrow; }));

            }

            this.LoadImportFiles();
        }

        private void ShowNetWorth()
        {
            decimal total = 0;
            foreach (Account a in this.myMoney.Accounts.GetAccounts(true))
            {
                total += a.BalanceNormalized;
            }
            this.ShowMessage("Net worth: " + total.ToString("C"));
        }

        private void LoadDatabase(string server, string databaseName, string userId, string password, string backupPath)
        {
            MyMoney newMoney = null;
            IDatabase database = null;
            Stopwatch watch = new Stopwatch();

#if PerformanceBlocks
            using var block = PerformanceBlock.Create(ComponentId.Money, CategoryId.Model, MeasurementId.Load);
#endif
            try
            {
                this.ShowMessage("Loading...");
                string ext = Path.GetExtension(databaseName).ToLowerInvariant();
                if (ext == ".xml")
                {
                    database = new XmlStore(databaseName, password)
                    {
                        UserId = userId,
                        Password = password,
                        BackupPath = backupPath,
                    };
                }
                else if (ext == ".bxml")
                {
                    database = new BinaryXmlStore(databaseName, password)
                    {
                        UserId = userId,
                        Password = password,
                        BackupPath = backupPath,
                    };
                }
                else if (databaseName.EndsWith(".sdf", StringComparison.OrdinalIgnoreCase))
                {
                    if (!SqlCeDatabase.IsSqlCEInstalled)
                    {
                        throw new Exception("SQL Express does not appear to be installed any more so we can't open your existing database. " +
                            "If you want to open it, then please visit http://www.microsoft.com/download/en/details.aspx?id=184 to install " +
                            "SQL Server Compact Edition 4.0 and try again");
                    }
                    else
                    {
                        database = new SqlCeDatabase()
                        {
                            DatabasePath = Path.GetFullPath(databaseName),
                            UserId = userId,
                            Password = password,
                            BackupPath = backupPath
                        };
                        database.Create();
                    }
                }
                else if (databaseName.EndsWith(".db", StringComparison.OrdinalIgnoreCase) || databaseName.EndsWith(".mmdb", StringComparison.OrdinalIgnoreCase))
                {
                    database = new SqliteDatabase()
                    {
                        DatabasePath = Path.GetFullPath(databaseName),
                        UserId = userId,
                        Password = password,
                        BackupPath = backupPath
                    };
                    database.Create();
                }
                else
                {
                    database = new SqlServerDatabase()
                    {
                        Server = server,
                        DatabasePath = databaseName,
                        UserId = userId,
                        Password = password,
                        BackupPath = backupPath,
                        SecurityService = new SecurityService()
                    };
                    database.Create();
                }


                if (database.UpgradeRequired)
                {
                    if (MessageBoxEx.Show(
                        @"Your database needs to be upgraded to the latest format;
                        \n
                        click YES to upgrade,
                        \n
                        click NO to leave your database untouched and abort loading",
                        "Confirm upgrade",
                        "Upgrade Required",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) == MessageBoxResult.Yes)
                    {
                        database.Upgrade();
                    }
                    else
                    {
                        return;
                    }
                }

                DatabaseSecurity.SaveDatabasePassword(database.DatabasePath, password);

                this.loadTime = NativeMethods.TickCount;
                watch.Start();

                newMoney = database.Load(this);

                watch.Stop();
            }
            catch (Exception ex)
            {
                this.log.Error("Error Loading Database", ex);
                this.ShowMessage("");
                MessageBoxEx.Show(ex.Message, "Error Loading Database", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            if (newMoney != null)
            {
                UiDispatcher.BeginInvoke(new Action(() =>
                {
                    this.database = database;
                    this.MenuFileAddUser.Visibility = database.SupportsUserLogin ? Visibility.Visible : Visibility.Collapsed;
                    this.CreateAttachmentDirectory();
                    this.CreateStatementsDirectory();
                    this.DataContext = newMoney; // this sets this.myMoney.
                    this.canSave = true;
                    this.isLoading = false;
                    this.UpdateDatabaseSettings(DatabaseSettings.LoadFrom(database));
                    string label = Path.GetFileName(database.DatabasePath);
                    var msg = "Loaded from " + label + " in " + (int)watch.Elapsed.TotalMilliseconds + " milliseconds";
#if SQL_ENCRYPTION_SUPPORTED
                    if (string.IsNullOrEmpty(password))
                    {
                        this.delayedActions.StartDelayedAction("NoPassword", () =>
                        {
                            string end = msg + " (database has no password!!)";
                            this.AnimateStatus(msg, end);
                        }, TimeSpan.FromSeconds(10));
                    }
#endif 
                    this.InternalShowMessage(msg);
                    this.skipMessagesUntil = DateTime.Now.AddSeconds(5);

                    this.recentFilesMenu.AddRecentFile(database.DatabasePath);
                }));
            }
        }

        private void UpdateDatabaseSettings(DatabaseSettings settings)
        {
            this.databaseSettings.PropertyChanged -= this.DatabaseSettings_PropertyChanged;
            this.databaseSettings = settings;
            this.accountsControl.DatabaseSettings = this.databaseSettings;
            this.databaseSettings.PropertyChanged += this.DatabaseSettings_PropertyChanged;
            if (this.databaseSettings.MigrateSettings(this.settings))
            {
                try
                {
                    this.databaseSettings.Save();
                    this.settings.Save();
                }
                catch (Exception ex)
                {
                    this.log.Error("Error saving updated settings", ex);
                    MessageBoxEx.Show("Error saving updated settings: " + ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            this.databaseSettings.RaiseAllEvents();
        }

        private void AnimateStatus(string start, string end)
        {
            if (this.animatedStatus == null)
            {
                this.animatedStatus = new AnimatedMessage((string value) => { this.StatusMessage.Content = value; });
            }
            this.animatedStatus.Start(start, end, TimeSpan.FromMilliseconds(50));
        }

        public IDatabase Database
        {
            get { return this.database; }
        }

        public static string ImportFileListPath
        {
            get
            {
                return Path.Combine(ProcessHelper.ImportFileListFolder, "imports.xml");
            }
        }

        private CreateDatabaseDialog InitializeCreateDatabaseDialog()
        {
            CreateDatabaseDialog frm = new CreateDatabaseDialog();
            return frm;
        }

        private void CreateAttachmentDirectory()
        {
            if (this.database != null)
            {
                string path = this.database.DatabasePath;
                this.settings.AttachmentDirectory = this.attachmentManager.SetupAttachmentDirectory(path);
            }
        }

        private void CreateStatementsDirectory()
        {
            if (this.database != null)
            {
                string path = this.database.DatabasePath;
                this.settings.StatementsDirectory = this.statementManager.SetupStatementsDirectory(path);
            }
        }

        private bool NewDatabase()
        {
            if (!this.SaveIfDirty())
            {
                return false;
            }

            if (this.database == null ||
                MessageBoxEx.Show("Are you sure you want to create a new money database?", "New Database",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
            {
                CreateDatabaseDialog frm = this.InitializeCreateDatabaseDialog();
                frm.Owner = this;
                frm.Mode = ConnectMode.Create;
                if (frm.ShowDialog() == false)
                {
                    return false;
                }

                this.canSave = false;
                try
                {
                    this.LoadDatabase(null, frm.Database, null, frm.Password, null);
                }
                catch (Exception ex)
                {
                    this.log.Error("Error creating new database", ex);
                    MessageBoxEx.Show(ex.Message, "Create Error", MessageBoxButton.OKCancel, MessageBoxImage.Error);
                    return false;
                }
                return true;
            }
            return false;
        }

        /// <summary>
        /// This method is only used during testing when we need to create a new test database on the fly.
        /// </summary>
        private void CreateNewDatabase(string databaseName)
        {
            try
            {
                if (databaseName.EndsWith(Walkabout.Data.SqlCeDatabase.OfficialSqlCeFileExtension, StringComparison.OrdinalIgnoreCase))
                {
                    databaseName = Path.GetFullPath(databaseName);
                    this.database = new Walkabout.Data.SqlCeDatabase()
                    {
                        DatabasePath = databaseName
                    };
                    this.database.Create();
                }
                else if (databaseName.EndsWith(Walkabout.Data.SqliteDatabase.OfficialSqliteFileExtension, StringComparison.OrdinalIgnoreCase))
                {
                    databaseName = Path.GetFullPath(databaseName);
                    this.database = new Walkabout.Data.SqliteDatabase()
                    {
                        DatabasePath = databaseName
                    };
                    this.database.Create();
                }
                else
                {
                    this.database = new SqlServerDatabase()
                    {
                        Server = ".\\SQLEXPRESS",
                        DatabasePath = databaseName,
                        SecurityService = new SecurityService()
                    };
                    this.database.Create();
                }

                MyMoney newMoney = this.database.Load(this);
                this.DataContext = newMoney;
                this.canSave = true;
                this.isLoading = false;
            }
            catch (Exception ex)
            {
                this.log.Error("Error creating new database", ex);
                MessageBoxEx.Show(ex.ToString(), "Error creating new database", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenDatabase()
        {
            if (!this.SaveIfDirty())
            {
                return;
            }

            CreateDatabaseDialog frm = this.InitializeCreateDatabaseDialog();
            frm.Owner = this;
            frm.Mode = ConnectMode.Open;
            if (frm.ShowDialog() == true)
            {
                try
                {
                    this.LoadDatabase(null, frm.Database, null, frm.Password, null);
                    this.CreateAttachmentDirectory();
                    this.CreateStatementsDirectory();
                }
                catch (Exception ex)
                {
                    this.log.Error("Error opening database", ex);
                    MessageBoxEx.Show(ex.ToString(), "Error opening database", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        internal bool SaveIfDirty()
        {
            return this.SaveIfDirty("Do you want to save your changes?", null);
        }

        internal bool SaveIfDirty(string message, string details)
        {
            if (this.dirty)
            {
                MessageBoxResult rc = MessageBoxEx.Show(message, "Save Changes", details, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

                if (rc == MessageBoxResult.No)
                {
                    return true;
                }
                else if (rc == MessageBoxResult.Yes)
                {
                    if (!this.Save())
                    {
                        return false;
                    }
                }
                else
                {
                    return false; // cancel.
                }
            }
            return true;
        }

        private bool Save()
        {
            this.canSave = true;
            try
            {
                this.Cursor = Cursors.Wait;
                Debug.Assert(this.database != null);

                Stopwatch watch = new Stopwatch();
                watch.Start();

                this.myMoney.Save(this.database);

                watch.Stop();
                string label = Path.GetFileName(this.database.DatabasePath);
                this.ShowMessage("Saved to " + label + " in " + (int)watch.Elapsed.TotalMilliseconds + " milliseconds");

                this.SetDirty(false);

                if (this.settings.PlaySounds)
                {
                    Sounds.PlaySound("Walkabout.Icons.Ding.wav");
                }
                return true;
            }
            catch (Exception ex)
            {
                this.log.Error("Error updating database", ex);
                MessageBoxEx.Show(ex.Message, "Error saving data", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            finally
            {
                this.Cursor = Cursors.Arrow;
            }
        }

        private bool PromptForPassword(out string password)
        {
            password = null;
            PasswordWindow pswd = new PasswordWindow();
            pswd.Owner = Application.Current.MainWindow;
            pswd.Optional = true;
            if (pswd.ShowDialog() == true)
            {
                password = pswd.PasswordConfirmation;
            }
            else
            {
                if (MessageBoxEx.Show("Are you sure you want to save the data without password protection?", "No Password", MessageBoxButton.YesNoCancel, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    return false;
                }
            }
            return true;
        }

        private void SaveAsSqlCe(string filename)
        {
            string password = null;
            if (!this.PromptForPassword(out password))
            {
                return;
            }

            SqlCeDatabase database = new SqlCeDatabase()
            {
                DatabasePath = filename,
                Password = password
            };
            this.SaveNewDatabase(database, password);
        }

        private void SaveNewDatabase(SqlServerDatabase database, string password)
        {
            try
            {
                if (this.database != null)
                {
                    // just in case user is saving over the same database file.
                    this.database.Disconnect();
                }

                // force all the data to be written.
                this.myMoney.MarkAllNew();

                // ensure schema exists
                database.LazyCreateTables();

                // save the settings
                DatabaseSecurity.SaveDatabasePassword(database.DatabasePath, password);
                this.settings.BackupPath = null;

                // switch over
                this.database = database;
                this.Save();

                this.CreateAttachmentDirectory();
                this.CreateStatementsDirectory();
                this.SetDirty(false);
            }
            catch (Exception ex)
            {
                this.log.Error("Error saving new database", ex);
                MessageBoxEx.Show(ex.Message, "Error Saving", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveAsSqlite(string filename)
        {
            string password = null;
            if (!this.PromptForPassword(out password))
            {
                return;
            }

            SqliteDatabase database = new SqliteDatabase()
            {
                DatabasePath = filename,
                Password = password
            };

            this.SaveNewDatabase(database, password);

        }

        private void SaveAsXml(string filename)
        {
            try
            {
                XmlStore xs = new XmlStore(filename, null);
                this.settings.BackupPath = null;

                this.database = xs;
                this.Save();
            }
            catch (Exception ex)
            {
                this.log.Error("Error saving xml", ex);
                MessageBoxEx.Show(ex.Message, "Error Saving", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveAsBinaryXml(string filename)
        {
            string password = null;
            if (!this.PromptForPassword(out password))
            {
                return;
            }

            try
            {
                BinaryXmlStore xs = new BinaryXmlStore(filename, password);
                DatabaseSecurity.SaveDatabasePassword(xs.DatabasePath, password);
                this.settings.BackupPath = null;

                this.database = xs;

                this.Save();
            }
            catch (Exception ex)
            {
                this.log.Error("Error saving binary xml", ex);
                MessageBoxEx.Show(ex.Message, "Error Saving", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExportCsv(string filename)
        {
            CsvStore csv = new CsvStore(filename, this.TransactionView.Rows);
            csv.Save(this.myMoney);
        }


        private TabItem ShowDownloadTab()
        {
            TabControl tc = this.TabForGraphs;
            TabItem item = this.TabDownload;
            item.Visibility = System.Windows.Visibility.Visible;
            tc.SelectedItem = item;
            return item;
        }

        private void OnDownloadTabClose(object sender, RoutedEventArgs e)
        {
            this.ofxController.Cancel();
            this.HideDownloadTab();
        }

        private void HideDownloadTab()
        {
            this.TabDownload.Visibility = System.Windows.Visibility.Hidden;
            this.TabForGraphs.SelectedItem = this.TabTrends;
        }

        private int ImportOfx(string[] files)
        {
            TabItem item = this.ShowDownloadTab();
            this.ofxController.BeginImport(this.myMoney, files);
            return 0;
        }

        private int ImportXml(string file)
        {
            var importer = new XmlImporter(this.myMoney, this);
            int total = importer.Import(file);
            Account acct = importer.LastAccount;

            var view = this.TransactionView;
            if (view.CheckTransfers() && acct != null)
            {
                view.ViewTransactionsForSingleAccount(acct, TransactionSelection.Last, -1);
            }
            return total;
        }


        private int ImportMoneyFile(string[] fileNames)
        {
            if (MessageBoxEx.Show("Merging money databases only works if both started with the same state and you just want to merge the deltas.  Do you want to continue?",
                "Merge Warning",
                MessageBoxButton.OKCancel, MessageBoxImage.Hand) == MessageBoxResult.OK)
            {
                MoneyFileImportDialog d = new MoneyFileImportDialog();
                d.Owner = this;
                d.Navigator = this;
                d.Import(this.myMoney, this.attachmentManager, this.statementManager, fileNames);
                d.Show();
            }
            return 0;
        }

        #endregion

        #region TRACK CHANGES

        private void OnChangedUI(object sender, ChangeEventArgs args)
        {
            bool chartsDirty = false;
            for (ChangeEventArgs e = args; e != null; e = e.Next)
            {
                if (e.Item is Transaction)
                {
                    if ((e.ChangeType != ChangeType.None && e.ChangeType != ChangeType.Changed) ||
                        (e.Name != "Status" && e.Name != "StatusString" && e.Name != "IsReconciling" && e.Name != "ReconciledDate" &&
                         e.Name != "Flags" && e.Name != "Unaccepted")) // technically going to Void and back could require chart update, but unaccepted or not makes no difference.
                    {
                        chartsDirty = true;
                    }
                }
                else if (e.Item is Payee)
                {
                    if ((e.ChangeType != ChangeType.None && e.ChangeType != ChangeType.Changed) ||
                        (e.Name != "UnacceptedTransactions" && e.Name != "Flags"))
                    {
                        chartsDirty = true;
                    }
                }
                else if (e.Item is Account)
                {
                    if ((e.ChangeType != ChangeType.None && e.ChangeType != ChangeType.Changed) ||
                        (e.Name != "Unaccepted"))
                    {
                        chartsDirty = true;
                    }
                }
                else if (e.Item is Security)
                {
                    Security s = (Security)e.Item;
                    if (this.TabStock.IsSelected && this.StockGraph.Generator is SecurityGraphGenerator sgen && sgen.security == s)
                    {
                        chartsDirty = true;
                    }
                    if (args.Name == "Price")
                    {
                        // if this is an owned stock then the networth may have just changed!
                        this.delayedActions.StartDelayedAction("updateBalance", this.UpdateBalance, TimeSpan.FromSeconds(1));
                    }
                }
                else
                {
                    // might need to update payee & category charts
                    chartsDirty = true;
                }
            }
            if (chartsDirty)
            {
                this.SetChartsDirty();
            }
        }

        private void OnDirtyChanged(object sender, EventArgs e)
        {
            if (this.isLoading) // ignore these.
            {
                return;
            }

            if (this.tracker.IsDirty)
            {
                UiDispatcher.BeginInvoke(new Action(() =>
                {
                    this.SetDirty(true);
                }));
            }
        }

        private bool dirty;

        private void SetDirty(bool dirty)
        {
            if (!dirty && this.tracker != null)
            {
                this.tracker.Clear();
            }
            this.dirty = dirty;
            this.UpdateCaption(this.caption);
            if (dirty)
            {
                this.SetChartsDirty();
            }
        }


        public class EventTracking
        {
            public string EventAction { get; set; }
            public string EventData { get; set; }
        }


        private void OnOpeningPendingChangeFlyout(object sender, object e)
        {
            this.pendingStack.Children.Clear();

            System.Windows.Input.CommandManager.InvalidateRequerySuggested();

            if (this.tracker != null)
            {
                this.pendingStack.Children.Add(this.tracker.GetSummary());
            }
        }

        private void PendingChangeClicked(object sender, object args)
        {
            this.Save();
        }

        #endregion

        #region Balancing

        private void OnAccountsPanelBalanceAccount(object sender, ChangeEventArgs e)
        {
            this.BalanceAccount((Account)e.Item);
        }

        public void BalanceAccount(Account a)
        {
            this.HideQueryPanel();
            this.HideBalancePanel(false, false);

            this.SetCurrentView<TransactionsView>();
            this.TransactionView.OnStartReconcile(a);

            this.balanceControl = new BalanceControl();
            this.balanceControl.Reconcile(this.myMoney, a, this.statementManager);
            this.balanceControl.StatementDateChanged += new EventHandler(this.OnBalanceStatementDateChanged);
            this.toolBox.Add("BALANCE", "BalanceSelector", this.balanceControl);
            this.toolBox.Selected = this.balanceControl;

            this.balanceControl.Balanced += new EventHandler<BalanceEventArgs>(this.OnButtonBalanceDone);
            this.balanceControl.Focus();
            this.OnBalanceStatementDateChanged(this, EventArgs.Empty);
        }

        private void OnBalanceStatementDateChanged(object sender, EventArgs e)
        {
            //
            // The user has changed some date in the Balance Control 
            // We will now update the transaction list view to reflect the new selected date range
            //
            this.TransactionView.SetReconcileDateRange(
                this.balanceControl.SelectedPreviousStatement,
                this.balanceControl.StatementDate,
                this.balanceControl.IsLatestStatement
                );
        }

        private void OnButtonBalanceDone(object sender, BalanceEventArgs e)
        {
            this.HideBalancePanel(e.Balanced, e.HasStatement);
        }

        private void HideBalancePanel(bool balanced, bool hasStatement)
        {
            if (this.balanceControl != null)
            {
                this.balanceControl.Balanced -= new EventHandler<BalanceEventArgs>(this.OnButtonBalanceDone);
                this.balanceControl.StatementDateChanged -= new EventHandler(this.OnBalanceStatementDateChanged);
                this.toolBox.Remove(this.balanceControl);
                this.balanceControl = null;
                this.toolBox.Selected = this.accountsControl;

                this.TransactionView.OnEndReconcile(!balanced, hasStatement);
            }
        }

        #endregion

        #region Reports Panel

        private ReportsControl ShowReportsPanel()
        {
            this.HideReportsPanel();
            this.HideRetirementPanel();
            this.reportsControl = new ReportsControl();
            this.reportsControl.TabIndex = 4;
            this.reportsControl.Name = "ReportsControl";
            this.toolBox.Add("REPORTS", "ReportsControl", this.reportsControl);
            this.toolBox.Selected = this.reportsControl;
            return this.reportsControl;
        }

        private void HideReportsPanel()
        {
            if (this.reportsControl != null)
            {
                this.toolBox.Remove(this.reportsControl);
                this.reportsControl = null;
                this.toolBox.Selected = this.accountsControl;
            }
        }

        private RetirementControl ShowRetirementPanel()
        {
            this.HideReportsPanel();
            this.HideRetirementPanel();
            this.retirementControl = new RetirementControl();
            this.retirementControl.TabIndex = 5;
            this.retirementControl.Name = "RetirementControl";
            this.toolBox.Add("RETIREMENT", "RetirementControl", this.retirementControl);
            this.toolBox.Selected = this.retirementControl;
            return this.retirementControl;
        }

        private void HideRetirementPanel()
        {
            if (this.retirementControl != null)
            {
                this.toolBox.Remove(this.retirementControl);
                this.retirementControl = null;
                this.toolBox.Selected = this.accountsControl;
            }
        }
        #endregion

        #region MANAGE VIEW

        private int ignoreViewChangeCount;

        private void OnBeforeViewStateChanged(object sender, EventArgs e)
        {
            if (this.ignoreViewChangeCount > 0)
            {
                this.ignoreViewChangeCount--;
            }
            else
            {
                this.SaveViewStateOfCurrentView();
            }
        }

        private AfterViewStateChangedEventArgs viewStateChanging;

        private void OnAfterViewStateChanged(object sender, AfterViewStateChangedEventArgs e)
        {
            if (this.CurrentView == null)
            {
                return;
            }

            this.viewStateChanging = e;

            if (sender is TransactionsView view)
            {
                this.SetCurrentView<TransactionsView>();

                // Search back in this.navigator for previously saved view state information so we can jump back to the same row we were on before.
                this.RestorePreviouslySavedSelection(view, e.SelectedRowId);

                this.TransactionView.QuickFilterUX.FilterText = this.TransactionView.QuickFilter;

                if (this.TransactionView.IsReconciling && this.balanceControl != null)
                {
                    this.toolBox.Selected = this.balanceControl;
                }
                else if (view.ActiveAccount != null)
                {
                    this.accountsControl.SelectedAccount = view.ActiveAccount;
                    this.toolBox.Selected = this.accountsControl;
                }
                else if (view.ActivePayee != null)
                {
                    this.payeesControl.Selected = view.ActivePayee;
                    this.toolBox.Selected = this.payeesControl;
                }
                else if (view.ActiveCategory != null)
                {
                    this.categoriesControl.Selected = view.ActiveCategory;
                    this.toolBox.Selected = this.categoriesControl;
                }
                else if (view.ActiveRental != null)
                {
                    if (this.rentsControl != null)
                    {
                        this.rentsControl.Selected = view.ActiveRental;
                        this.toolBox.Selected = this.rentsControl;
                    }
                }
                else if (view.ActiveSecurity != null)
                {
                    var s = view.ActiveSecurity;
                    this.securitiesControl.Selected = s;
                    this.toolBox.Selected = this.securitiesControl;
                    this.StockGraph.Generator = null; // wait for stock history to load.

                    // Async load of security info.
                    var mgr = (StockQuoteManager)this.quotes;
                    if (mgr != null)
                    {
                        mgr.HistoryAvailable -= this.OnStockHistoryAvailable;
                        mgr.HistoryAvailable += this.OnStockHistoryAvailable;
                        if (!string.IsNullOrEmpty(s.Symbol))
                        {
                            mgr.BeginDownloadHistory(s.Symbol);
                        }
                    }
                }

            }
            else
            {
                LoansView otherPossibleView = this.CurrentView as LoansView;
                if (otherPossibleView != null)
                {
                    this.accountsControl.SelectedAccount = otherPossibleView.AccountSelected;
                    this.toolBox.Selected = this.accountsControl;
                }
            }

            if (this.toolBox.Selected != this.retirementControl)
            {
                this.HideRetirementPanel();
            }
            if (this.toolBox.Selected != this.reportsControl)
            {
                this.HideReportsPanel();
            }

            this.viewStateChanging = null;
            this.SetChartsDirty();

            //
            // All views must prepare a nice caption that we will show in the Main window title bar
            //
            this.UpdateCaption(this.CurrentView.Caption);

        }

        private void OnStockHistoryAvailable(object sender, StockQuoteHistory e)
        {
            if (this.CurrentView is TransactionsView view)
            {
                var security = view.ActiveSecurity;
                if (security != null && e != null && security.Symbol == e.Symbol)
                {
                    TransactionCollection tc = view.TheActiveGrid.ItemsSource as TransactionCollection;
                    if (tc != null)
                    {
                        this.FillInMissingUnitPrices(view, security, tc.GetOriginalTransactions());
                    }
                }
            }
        }

        private async void FillInMissingUnitPrices(TransactionsView view, Security security, IEnumerable<Transaction> transactions)
        {
#if PerformanceBlocks
            using var block = PerformanceBlock.Create(ComponentId.Money, CategoryId.View, MeasurementId.UpdateStockQuoteHistory);
#endif
            StockQuoteManager manager = (StockQuoteManager)this.quotes;
            StockQuoteHistory history = await manager.GetCachedHistory(security.Symbol);
            if (history != null)
            {
                List<StockQuote> sorted = history.GetSorted();

                if (sorted.Count == 0)
                {
                    // there's nothing in the history list 
                    return;
                }

                // Ok, so the list of transactions should all be investments related to this security and 
                // we have a stock quote history which can be used to fill in any missing details on the
                // UnitPrices associated with this stock (for example, Dividends may be missing UnitPrice).
                int pos = 0;
                bool changed = false;
                try
                {
                    this.myMoney.BeginUpdate(this);
                    StockQuote quote = sorted[0];
                    foreach (Transaction t in transactions)
                    {
                        Investment i = t.Investment;
                        if (i != null && i.Security == security)
                        {
                            while (pos < sorted.Count)
                            {
                                StockQuote nextQuote = sorted[pos];
                                if (nextQuote.Date > t.Date)
                                {
                                    break;
                                }
                                quote = nextQuote;
                                pos++;
                            }
                            if (t.Date >= quote.Date)
                            {
                                if (i.UnitPrice == 0)
                                {
                                    i.UnitPrice = quote.Close;
                                    changed = true;
                                }
                                else if (i.UnitPrice != quote.Close)
                                {
                                    if (i.TradeType == InvestmentTradeType.Buy || i.TradeType == InvestmentTradeType.Sell)
                                    {
                                        // normal for this to be a bit different, should we do a a sanity check though?
                                    }
                                    else
                                    {
                                        Debug.WriteLine(string.Format("{0}: {1} close price {2} on {3} didn't match our transaction at {4} UnitPrice {5}",
                                            t.Account.Name, security.Symbol, quote.Close, quote.Date.ToShortDateString(), t.Date.ToShortDateString(), t.InvestmentUnitPrice));
                                    }
                                }
                            }
                        }
                    }
                }
                finally
                {
                    this.myMoney.EndUpdate();
                }
                if (changed && view.ActiveSecurity == security)
                {
                    view.UpdateView(TransactionSelection.Current, view.SelectedRowId);
                }
            }
        }

        private void RestorePreviouslySavedSelection(IView view, long selectedRowId)
        {
            for (int i = this.navigator.Count - 1; i >= 0; i--)
            {
                ViewCommand vc = this.navigator[i] as ViewCommand;
                if (vc != null)
                {
                    TransactionViewState ts = vc.State as TransactionViewState;
                    if (ts != null)
                    {
                        TransactionViewState vs = view.ViewState as TransactionViewState;
                        if (vs != null && vs.Account == ts.Account && vs.Category == ts.Category && vs.Payee == ts.Payee && vs.Rental == ts.Rental)
                        {
                            // If the view was already told to navigate to a specific transaction, then we need to honor that and not override it.
                            if (this.TransactionView.SelectedRowId != selectedRowId)
                            {
                                this.TransactionView.SelectedRowId = ts.SelectedRow;
                            }
                            break;
                        }
                    }
                }
            }
        }

        public void ShowTransfers(Account a)
        {
            this.SetCurrentView<TransactionsView>();
            this.TransactionView.ViewTransfers(a);
        }

        private void TrackSelectionChanges()
        {
            if (this.viewStateChanging != null && this.viewStateChanging.SelectedRowId != -1)
            {
                // then we're navigating to a specific row, so don't restore previous row.
                return;
            }

            // Find current view in the history and restore it's current selection
            for (int i = this.navigator.Count - 1; i >= 0; i--)
            {
                ViewCommand vs = this.navigator[i] as ViewCommand;
                if (vs != null)
                {
                    if (vs.View == this.TransactionView)
                    {
                        TransactionViewState state = vs.State as TransactionViewState;
                        if (state != null)
                        {
                            TransactionsView view = this.TransactionView;
                            string account = view.ActiveAccount != null ? view.ActiveAccount.Name : null;
                            string payee = view.ActivePayee != null ? view.ActivePayee.Name : null;
                            string category = view.ActiveCategory != null ? view.ActiveCategory.Name : null;
                            string security = view.ActiveSecurity != null ? view.ActiveSecurity.Name : null;
                            string rental = view.ActiveRental != null ? view.ActiveRental.Name : null;

                            if (state.Account == account &&
                                state.Payee == payee &&
                                state.Category == category &&
                                state.Security == security &&
                                state.Rental == rental)
                            {
                                // Restore previously selected row.
                                view.SelectedRowId = state.SelectedRow;
                                return;
                            }
                        }
                    }

                    if (vs.View is LoansView)
                    {
                        // Loan account was selected
                        return;
                    }
                }
            }
        }

        #endregion

        #region Manage Graph

        private bool inGraphMouseDown;

        private void OnGraphMouseDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                this.inGraphMouseDown = true;
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    Transaction t = this.TransactionGraph.SelectedItem as Transaction;
                    if (t != null)
                    {
                        IView view = this.TransactionView;
                        view.SelectedRow = t;
                    }
                }
            }
            finally
            {
                this.inGraphMouseDown = false;
            }
        }

        private void 
            HistoryChart_SelectionChanged(object sender, EventArgs e)
        {
            HistoryChartColumn selection = this.HistoryChart.Selection;
            if (selection != null)
            {
                this.TransactionView.QuickFilter = ""; // need to clear this as they might conflict.
                var view = this.TransactionView;
                view.AddHistoryFilter(selection.StartDate, selection.EndDate);
            }
        }

        /// <summary>
        /// Return the category if it is a parent, otherwise, return it's parent. 
        /// This ensures the HistoryChart always has something interesting to show.
        /// </summary>
        private Category GetParentCategory(Category c)
        {
            if (c == null)
            {
                return null;
            }

            return c.HasSubcategories ? c : (c.ParentCategory != null ? c.ParentCategory : c);
        }

        private void UpdateCharts()
        {
            if (this.inGraphMouseDown)
            {
                return;
            }

#if PerformanceBlocks
            using var block = PerformanceBlock.Create(ComponentId.Money, CategoryId.View, MeasurementId.UpdateCharts);
#endif
            this.myMoney.BeginUpdate(this);
            try
            {

                if (this.CurrentView == this.TransactionView)
                {
                    //-------------------------------------------------------------
                    // Only update the overtime graph if it is currently being displayed

                    Category filter = this.TransactionView.ActiveCategory;

                    bool pieChartSelected = this.TabExpenses.IsSelected || this.TabIncomes.IsSelected;

                    if (this.TransactionView.ActiveCategory != null ||
                        this.TransactionView.ActivePayee != null)
                    {
                        bool historyWasNotVisible = this.TabHistory.Visibility != System.Windows.Visibility.Visible;
                        this.TabHistory.Visibility = System.Windows.Visibility.Visible;
                        this.TabTrends.Visibility = System.Windows.Visibility.Visible;

                        this.UpdateHistoryChart();

                        if ((historyWasNotVisible || this.TabLoan.IsSelected || this.TabRental.IsSelected) && !pieChartSelected)
                        {
                            this.TabHistory.IsSelected = true;
                        }
                    }
                    else if (this.TransactionView.ActiveAccount != null)
                    {
                        this.TabTrends.Visibility = System.Windows.Visibility.Visible;
                        this.TabHistory.Visibility = System.Windows.Visibility.Visible;
                        if (this.TabLoan.IsSelected || this.TabRental.IsSelected)
                        {
                            this.HistoryChart.Selection = null;
                            this.TabTrends.IsSelected = true;
                        }
                        this.UpdateHistoryChart();
                    }

                    this.UpdateTransactionGraph(this.TransactionView.Rows, this.TransactionView.ActiveAccount, this.TransactionView.ActiveCategory);

                    // expense categories.
                    this.TabExpenses.Visibility = System.Windows.Visibility.Visible;
                    Category parent = this.GetParentCategory(filter);
                    IList<Transaction> rows = this.TransactionView.Rows as IList<Transaction>;

                    if (parent != filter)
                    {
                        rows = this.myMoney.Transactions.GetTransactionsByCategory(parent, null);
                    }
                    if (parent == null)
                    {
                        // sometimes we have custom rows from a report, like cash flow report that is
                        // a categorized group, but we didn't get a "filter" for it, but we can find this out here
                        // so we get a nice pie chart breakdown of the reported rows.
                        parent = this.FindCommonParent(rows);
                    }

                    this.PieChartExpenses.CategoryFilter = parent;
                    this.PieChartExpenses.Unknown = this.myMoney.Categories.Unknown;
                    this.PieChartExpenses.Transactions = rows;

                    // income categories
                    this.TabIncomes.Visibility = System.Windows.Visibility.Visible;

                    this.PieChartIncomes.CategoryFilter = parent;
                    this.PieChartIncomes.Unknown = this.myMoney.Categories.Unknown;
                    this.PieChartIncomes.Transactions = rows;

                    // view the stock history
                    if (this.TransactionView.ActiveSecurity != null)
                    {
                        this.TabStock.Visibility = System.Windows.Visibility.Visible;
                    }
                    else
                    {
                        if (this.TabStock.IsSelected)
                        {
                            this.TabStock.IsSelected = false;
                            this.TabTrends.IsSelected = true;
                        }
                        this.TabStock.Visibility = System.Windows.Visibility.Collapsed;
                    }

                    // Hide these Tabs
                    this.TabLoan.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabRental.Visibility = System.Windows.Visibility.Collapsed;

                }
                else if (this.CurrentView is LoansView)
                {
                    this.TabLoan.Visibility = System.Windows.Visibility.Visible;
                    this.TabLoan.IsSelected = true;

                    // Hide these TABS
                    this.TabTrends.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabIncomes.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabExpenses.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabStock.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabHistory.Visibility = System.Windows.Visibility.Collapsed;

                    LoansView loandView = this.CurrentView as LoansView;
                    this.LoanChart.LoanPayments = loandView.LoanPayments;
                }
                else if (this.CurrentView is RentSummaryView)
                {
                    // Show these TABS
                    this.TabRental.Visibility = System.Windows.Visibility.Visible;
                    this.TabRental.IsSelected = true;


                    // Hide these TABS
                    this.TabTrends.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabIncomes.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabExpenses.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabStock.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabLoan.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabHistory.Visibility = System.Windows.Visibility.Collapsed;

                    // Set the data for the graph
                    this.RentalChart.ProfitsAndLostEntries.Clear();

                    if (this.RentalChart.IsVisible)
                    {
                        if (this.rentsControl.Selected is RentBuilding)
                        {
                            RentBuilding selected = this.rentsControl.Selected as RentBuilding;

                            foreach (RentalBuildingSingleYear rbsy in selected.Years.Values)
                            {
                                this.RentalChart.ProfitsAndLostEntries.Add(
                                    new RentalData()
                                    {
                                        Label = rbsy.Period,
                                        Income = Convert.ToDouble(Math.Abs(rbsy.TotalIncome)),
                                        ExpenseTaxes = Convert.ToDouble(Math.Abs(rbsy.TotalExpensesGroup.TotalTaxes)),
                                        ExpenseRepair = Convert.ToDouble(Math.Abs(rbsy.TotalExpensesGroup.TotalRepairs)),
                                        ExpenseMaintenance = Convert.ToDouble(Math.Abs(rbsy.TotalExpensesGroup.TotalMaintenance)),
                                        ExpenseManagement = Convert.ToDouble(Math.Abs(rbsy.TotalExpensesGroup.TotalManagement)),
                                        ExpenseInterest = Convert.ToDouble(Math.Abs(rbsy.TotalExpensesGroup.TotalInterest))
                                    });
                            }
                        }
                        else if (this.rentsControl.Selected is Walkabout.Data.RentalBuildingSingleYear)
                        {
                            RentalBuildingSingleYear selected = this.rentsControl.Selected as RentalBuildingSingleYear;
                        }

                        this.RentalChart.ProfitsAndLostEntries.Reverse();
                        this.RentalChart.RenderChart();
                    }

                }
                else if (this.CurrentView is SecuritiesView)
                {
                    this.TabTrends.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabHistory.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabExpenses.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabIncomes.Visibility = System.Windows.Visibility.Collapsed;
                    this.TabStock.Visibility = System.Windows.Visibility.Visible;
                    this.TabStock.IsSelected = true;
                }
            }
            finally
            {
                this.myMoney.EndUpdate();
            }

        }

        private Category FindCommonParent(IList<Transaction> rows)
        {
            Category c = null;
            if (rows == null)
            {
                return null;
            }
            foreach (var t in rows)
            {
                Category tc = t.Category;
                if (tc == null)
                {
                    return null; // cannot have a common root in this case.
                }
                if (c == null)
                {
                    c = tc.Root;
                }
                else if (c != tc.Root)
                {
                    return null;
                }
            }
            // ah ha, then we do have a common root!
            return c;
        }

        private void UpdateHistoryChart()
        {
            if (this.TransactionView.ViewModel == null)
            {
                return;
            }
            this.HistoryChart.FiscalYearStart = this.databaseSettings.FiscalYearStart;

            // pick a color based on selected category or payee.
            Category cat = this.TransactionView.ActiveCategory;
            Payee payee = this.TransactionView.ActivePayee;
            Brush brush = null; // this will request the default color.
            if (cat != null)
            {
                if (!string.IsNullOrEmpty(cat.InheritedColor))
                {
                    Color c = ColorAndBrushGenerator.GenerateNamedColor(cat.InheritedColor);
                    brush = new SolidColorBrush(c);
                }
            }
            if (brush == null && payee != null)
            {
                Color c = ColorAndBrushGenerator.GenerateNamedColor(payee.Name);
                brush = new SolidColorBrush(c);
            }
            HistoryChartColumn selection = this.HistoryChart.Selection;
            List<HistoryDataValue> rows = new List<Charts.HistoryDataValue>();
            foreach (var transaction in this.TransactionView.ViewModel)
            {
                if (transaction.Transfer != null)
                {
                    continue;
                }

                decimal amount;

                switch (this.TransactionView.ActiveViewName)
                {
                    case TransactionViewName.ByCategory:
                    case TransactionViewName.ByCategoryCustom:
                        amount = transaction.CurrencyNormalizedAmount(transaction.AmountMinusTax);
                        break;

                    case TransactionViewName.ByPayee:
                        amount = transaction.CurrencyNormalizedAmount(transaction.Amount);
                        break;

                    default:
                        amount = transaction.Amount;
                        break;
                }
                // Todo Trend graph is inconsistent with the below ...
                if (transaction.Investment != null)
                {
                    if (transaction.InvestmentType == InvestmentType.Add)
                    {
                        // add the value of this event to the amount of this transaction
                        amount += transaction.Investment.UnitPrice * transaction.Investment.Units;
                    }
                    else if (transaction.InvestmentType == InvestmentType.Remove)
                    {
                        // subtract the value of this event to the amount of this transaction
                        amount -= transaction.Investment.UnitPrice * transaction.Investment.Units;
                    }
                }
                rows.Add(new HistoryDataValue()
                {
                    Date = transaction.Date,
                    UserData = transaction,
                    Value = amount
                });
            }
            if (selection == null)
            {
                selection = new Charts.HistoryChartColumn() { Range = HistoryRange.Year };
            }
            selection.Values = rows;
            selection.Brush = brush;
            if (selection.StartDate == DateTime.MinValue)
            {
                selection.StartDate = selection.ActualStartDate;
            }
            this.HistoryChart.Selection = selection;
        }

        private bool generatingTrendGraph;

        private async void UpdateTransactionGraph(IEnumerable data, Account account, Category category)
        {
            if (account != null && (account.Type == AccountType.Retirement || account.Type == AccountType.Brokerage))
            {
                if (!this.generatingTrendGraph)
                {
                    try
                    {
                        // only allow one at a time, since cancellation/restart is not efficient.
                        this.generatingTrendGraph = true;
                        this.TransactionGraph.Generator = null;
                        var gen = new BrokerageAccountGraphGenerator(this.myMoney, this.cache, account);
                        var sp = (IServiceProvider)this;
                        // Prepare is slow, but it can be done entirely on a background thread.
                        await Task.Run(async () => await gen.Prepare((IStatusService)sp.GetService(typeof(IStatusService))));
                        if (this.TransactionView.ActiveAccount == account)
                        {
                            this.TransactionGraph.Generator = gen;
                        }
                    }
                    finally
                    {
                        this.generatingTrendGraph = false;
                    }
                }
            }
            else
            {
                this.TransactionGraph.Generator = new TransactionGraphGenerator(data, account, category, this.TransactionView.ActiveViewName);
            }
        }

        private void UpdateCategoryColors()
        {
            foreach (Category c in this.myMoney.Categories.GetRootCategories())
            {
                if (!string.IsNullOrEmpty(c.Color))
                {
                    try
                    {
                        Color color = (Color)ColorConverter.ConvertFromString(c.Color);
                        ColorAndBrushGenerator.SetNamedColor(c.GetFullName(), color);
                    }
                    catch
                    {
                    }
                }
            }
        }

        private void PieChartSelectionChanged(object sender, EventArgs e)
        {
            CategoryChart chart = (CategoryChart)sender;
            CategoryData data = chart.Selection;
            if (data != null)
            {
                TransactionsView view = this.TransactionView;
                view.AddCategoryFilter(data.Category);
            }
        }

        #endregion

        #region Manage Query


        private void ShowQueryPanel()
        {
            this.MenuQueryShowForm.IsChecked = true;
            this.SetCurrentView<TransactionsView>();
            this.CurrentView.IsQueryPanelDisplayed = true;
            this.TransactionView.QueryPanel.OnShow();
        }

        private void HideQueryPanel(bool force = false)
        {
            if (force || this.MenuQueryShowForm.IsChecked)
            {
                this.MenuQueryShowForm.IsChecked = false;
                this.CurrentView.IsQueryPanelDisplayed = false;

                // Come back to the View state that we had before entering Query View
                this.Back();
                this.Forward();
            }
        }

        private void OnQueryPanelIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            this.MenuQueryShowForm.IsChecked = (bool)e.NewValue;
        }

        private void OnCommandAdhocQuery(object sender, ExecutedRoutedEventArgs e)
        {
            SqlServerDatabase realDb = this.database as SqlServerDatabase;
            if (realDb != null)
            {
                FreeStyleQueryDialog dialog = new FreeStyleQueryDialog(this.myMoney, realDb);
                dialog.Show();
            }
        }


        private void OnCommandShowQuery(object sender, ExecutedRoutedEventArgs e)
        {
            this.MenuQueryShowForm.IsChecked = !this.MenuQueryShowForm.IsChecked;
            if (this.MenuQueryShowForm.IsChecked)
            {
                this.ShowQueryPanel();

            }
            else
            {
                this.HideQueryPanel(true);
            }
        }

        private void OnCommandQueryRun(object sender, ExecutedRoutedEventArgs e)
        {
            try
            {
                this.ExecuteQuery();
            }
            catch (Exception ex)
            {
                this.log.Error("Error during query", ex);
                MessageBoxEx.Show(ex.ToString(), "Unhandled Exception", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExecuteQuery()
        {
            if (this.TransactionView.QueryPanel != null)
            {
                this.settings.Query = this.TransactionView.QueryPanel.GetQuery();
                TransactionsView view = this.TransactionView;
                view.ViewTransactionsForAdvancedQuery(this.settings.Query);
            }
        }

        private void OnCommandQueryClear(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.TransactionView.QueryPanel != null)
            {
                this.TransactionView.QueryPanel.Clear();
            }
        }

        private void OnQueryPanelGridSplitterDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            double change = e.VerticalChange;
        }


        #endregion

        #region IServiceProvider Members


        object IServiceProvider.GetService(Type service)
        {
            if (service == typeof(MyMoney))
            {
                return this.myMoney;
            }
            else if (service == typeof(Settings))
            {
                return this.settings;
            }
            else if (service == typeof(Currencies))
            {
                return this.myMoney.Currencies;
            }
            else if (service == typeof(DatabaseSettings))
            {
                return this.databaseSettings;
            }
            else if (service == typeof(AccountsControl))
            {
                return this.accountsControl;
            }
            else if (service == typeof(CategoriesControl))
            {
                return this.categoriesControl;
            }
            else if (service == typeof(PayeesControl))
            {
                return this.payeesControl;
            }
            else if (service == typeof(RentsControl))
            {
                return this.rentsControl;
            }
            else if (service == typeof(Accordion))
            {
                return this.toolBox;
            }
            else if (service == typeof(StockQuoteManager))
            {
                return this.quotes;
            }
            else if (service == typeof(StockQuoteCache))
            {
                return this.cache;
            }
            else if (service == typeof(ExchangeRateService))
            {
                return this.exchangeRates;
            }
            else if (service == typeof(IStatusService))
            {
                return this;
            }
            else if (service == typeof(QueryViewControl))
            {
                return this.TransactionView.QueryPanel;
            }
            else if (service == typeof(MainWindow))
            {
                return this;
            }
            else if (service == typeof(IViewNavigator))
            {
                return this;
            }
            else if (service == typeof(IDatabase))
            {
                return this.database;
            }
            else if (service == typeof(AttachmentManager))
            {
                return this.attachmentManager;
            }
            else if (service == typeof(StatementManager))
            {
                return this.statementManager;
            }
            else if (service == typeof(OutputPane))
            {
                return this.OutputView;
            }
            else if (service == typeof(TransactionCollection))
            {
                return this.TransactionView.ViewModel;
            }
            else if (service == typeof(FlowDocumentView))
            {
                return this.GetOrCreateView<FlowDocumentView>();
            }
            else if (service == typeof(DownloadControl))
            {
                TabItem item = this.ShowDownloadTab();
                return item.Content as DownloadControl;
            }
            else if (service == typeof(ReportsControl))
            {
                return this.ShowReportsPanel();
            }
            else if (service == typeof(RetirementControl))
            {
                return this.ShowRetirementPanel();
            }
            return null;
        }

        #endregion

        #region Edit Menu        

        private void OnCommandCanUndo(object sender, CanExecuteRoutedEventArgs e)
        {
            // not implemented yet
            e.CanExecute = false;
            e.Handled = true;
        }

        private void OnCommandUndo(object sender, ExecutedRoutedEventArgs e)
        {
        }

        private void OnCommandCanRedo(object sender, CanExecuteRoutedEventArgs e)
        {
            // not implemented yet
            e.CanExecute = false;
            e.Handled = true;
        }
        private void OnCommandRedo(object sender, ExecutedRoutedEventArgs e)
        {
        }
        private void OnCommandCanCut(object sender, CanExecuteRoutedEventArgs e)
        {
            IClipboardClient c = this.GetClipboardClient(Keyboard.FocusedElement);
            if (c != null)
            {
                e.CanExecute = c.CanCut;
                e.Handled = true;
            }
        }
        private void OnCommandCut(object sender, ExecutedRoutedEventArgs e)
        {
            IClipboardClient c = this.GetClipboardClient(Keyboard.FocusedElement);
            if (c != null)
            {
                c.Cut();
            }
        }
        private void OnCommandCanCopy(object sender, CanExecuteRoutedEventArgs e)
        {
            IClipboardClient c = this.GetClipboardClient(Keyboard.FocusedElement);
            if (c != null)
            {
                e.CanExecute = c.CanCopy;
                e.Handled = true;
            }
        }

        private void OnCommandCopy(object sender, ExecutedRoutedEventArgs e)
        {
            IClipboardClient c = this.GetClipboardClient(Keyboard.FocusedElement);
            if (c != null)
            {
                try
                {
                    c.Copy();
                    e.Handled = true;
                }
                catch (Exception ex)
                {
                    this.log.Error("Copy Error", ex);
                    MessageBoxEx.Show(ex.Message, "Copy Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        private void OnCommandCanPaste(object sender, CanExecuteRoutedEventArgs e)
        {
            IClipboardClient c = this.GetClipboardClient(Keyboard.FocusedElement);
            if (c != null)
            {
                e.CanExecute = c.CanPaste;
                e.Handled = true;
            }
        }
        private void OnCommandPaste(object sender, ExecutedRoutedEventArgs e)
        {
            IClipboardClient c = this.GetClipboardClient(Keyboard.FocusedElement);
            if (c != null)
            {
                try
                {
                    c.Paste();
                    e.Handled = true;
                }
                catch (Exception ex)
                {
                    this.log.Error("Paste Error", ex);
                    MessageBoxEx.Show(ex.Message, "Paste Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        private void OnCommandCanDelete(object sender, CanExecuteRoutedEventArgs e)
        {
            IClipboardClient c = this.GetClipboardClient(Keyboard.FocusedElement);
            if (c != null)
            {
                e.CanExecute = c.CanDelete;
                e.Handled = true;
            }
        }
        private void OnCommandDelete(object sender, ExecutedRoutedEventArgs e)
        {
            IClipboardClient c = this.GetClipboardClient(Keyboard.FocusedElement);
            if (c != null)
            {
                try
                {
                    c.Delete();
                    e.Handled = true;
                }
                catch (Exception ex)
                {
                    this.log.Error("Delete Error", ex);
                    MessageBoxEx.Show(ex.Message, "Delete Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        #endregion

        #region Reports Menu        

        private void OnFlowDocumentViewClosed(object sender, EventArgs e)
        {
            this.SetCurrentView<TransactionsView>();
        }

        private ReportEventHandler reportHandler;


        private void OnReportCreated(object sender, IReport report)
        {
            report.LoadState(this.GetReportPath());

            using (this.reportHandler)
            {
                // dispose previous report handler.
            }

            this.reportHandler = new ReportEventHandler(this, report);
        }

        private void OnCommandNetWorth(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportNetworth");
            HelpService.SetHelpKeyword(view, "Reports/NetworthReport/");
            NetWorthReport report = new NetWorthReport(view) { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnCommandFutureBills(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "FutureBillsReport");
            HelpService.SetHelpKeyword(view, "Reports/FutureBillsReport/");
            FutureBillsReport report = new FutureBillsReport() { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnCommandAccountSummary(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "AccountSummaryReport");
            HelpService.SetHelpKeyword(view, "Reports/AccountSummaryReport/");
            AccountSummaryReport report = new AccountSummaryReport(view) { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnCommandRetirementPlan(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "RetirementPlanReport");
            HelpService.SetHelpKeyword(view, "Reports/RetirementPlanReport/");
            RetirementPlanReport report = new RetirementPlanReport(view) { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnReportCategorySelected(object sender, Category c)
        {
            this.ViewTransactionsByCategory(c);
        }

        private void OnReportPayeeSelected(object sender, Payee p)
        {
            this.ViewTransactionsByPayee(p);
        }

        private Report currentReport;

        private async void GenerateReport(Report report)
        {
            this.currentReport = report;
            if (this.CurrentView is FlowDocumentView view && view.Visibility == Visibility.Visible && report != null)
            {
                report.DefaultCurrency = this.myMoney.Currencies.DefaultCurrency;
                await view.Generate(report);
            }
        }

        private void OnCommandReportInvestment(object sender, ExecutedRoutedEventArgs e)
        {
            this.ViewInvestmentPortfolio();
        }

        private void ViewInvestmentPortfolio()
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportPortfolio");
            HelpService.SetHelpKeyword(view, "Reports/InvestmentPortfolio/");
            PortfolioReport report = new PortfolioReport(view)
            {
                ShowPanel = true,
                ServiceProvider = this
            };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnReportDrillDown(object sender, SecurityGroup e)
        {
            // create new report just for this drill down in security group.
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportPortfolio");
            HelpService.SetHelpKeyword(view, "Reports/InvestmentPortfolio/");
            PortfolioReport report = new PortfolioReport(view)
            {
                ServiceProvider = this,
                SelectedGroup = e,
                ReportDate = e.Date,
            };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnReportCashDrillDown(object sender, AccountGroup e)
        {
            // create new report just for this drill down to show specific account cash-only balances.
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportPortfolio");
            HelpService.SetHelpKeyword(view, "Reports/InvestmentPortfolio/");            
            PortfolioReport report = new PortfolioReport(view)
            {
                ServiceProvider = this,
                AccountGroup = e,
            };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnTaxReport(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportTaxes");
            HelpService.SetHelpKeyword(view, "Reports/TaxReport/");
            TaxReport report = new TaxReport() { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnCommandW2Report(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportW2");
            HelpService.SetHelpKeyword(view, "Reports/W2Report/");            
            W2Report report = new W2Report() { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void HasActiveAccount(object sender, CanExecuteRoutedEventArgs e)
        {
            TransactionsView view = this.CurrentView as TransactionsView;
            e.CanExecute = view != null && view.ActiveAccount != null;
        }

        private void OnCommandReportCashFlow(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportCashFlow");
            CashFlowReport report = new CashFlowReport() { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnCommandReportCashFlowForecast(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportCashFlowForecast");
            CashFlowForecastReport report = new CashFlowForecastReport() { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        private void OnCommandReportUnaccepted(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
            view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportUnaccepted");
            var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            FlowDocumentReportWriter writer = new FlowDocumentReportWriter(view.DocumentViewer.Document, pixelsPerDip);
            UnacceptedReport report = new UnacceptedReport() { ServiceProvider = this };
            this.OnReportCreated(this, report);
            this.GenerateReport(report);
        }

        #endregion

        #region COMMANDS

        private void OnRemovedUnusedSecurities(object sender, RoutedEventArgs e)
        {
            this.myMoney.RemoveUnusedSecurities();
        }

        private void OnResetCategoryFrequencies(object sender, RoutedEventArgs e)
        {
            this.myMoney.ResetCategoryFrequencies();
        }

        private void OnCommandFileNew(object sender, ExecutedRoutedEventArgs e)
        {
            this.NewDatabase();
        }

        private void OnCommandFileOpen(object sender, ExecutedRoutedEventArgs e)
        {
            this.OpenDatabase();
        }

        private void OnCommandFileSave(object sender, ExecutedRoutedEventArgs e)
        {
            this.TransactionView.Commit();
            this.Save();
        }

        private void OnCommandCanSave(object sender, CanExecuteRoutedEventArgs e)
        {
            e.CanExecute = this.canSave;
            e.Handled = true;
        }

        private void OnCommandFileSaveAs(object sender, ExecutedRoutedEventArgs e)
        {
            this.TransactionView.Commit();
            SaveFileDialog saveFileDialog1 = new SaveFileDialog();

            List<string> fileTypes = new List<string>();
            fileTypes.Add(Properties.Resources.MoneySQLLiteFileFilter);
            fileTypes.Add(Properties.Resources.XmlFileFilter);
            fileTypes.Add(Properties.Resources.BinaryXmlFileFilter);
            fileTypes.Add(Properties.Resources.CsvFileFilter);

            saveFileDialog1.Filter = string.Join("|", fileTypes.ToArray());
            saveFileDialog1.FilterIndex = 1;
            saveFileDialog1.RestoreDirectory = true;
            saveFileDialog1.OverwritePrompt = false;

            if (saveFileDialog1.ShowDialog(this) == true)
            {
                string fname = saveFileDialog1.FileName;
                if (File.Exists(fname))
                {
                    MessageBoxEx.Show("Sorry that file already exists, please try a new name.", "Save As Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                string ext = Path.GetExtension(fname);
                switch (ext.ToLowerInvariant())
                {
                    case ".sdf":
                        this.SaveAsSqlCe(fname);
                        break;
                    case ".db":
                    case ".mmdb":
                        this.SaveAsSqlite(fname);
                        break;
                    case ".xml":
                        this.SaveAsXml(fname);
                        break;
                    case ".bxml":
                        this.SaveAsBinaryXml(fname);
                        break;
                    case ".csv":
                        this.ExportCsv(fname);
                        break;
                    default:
                        MessageBoxEx.Show(string.Format("Don't know how to write file of type '{0}'", ext), "Save As Error", MessageBoxButton.OK, MessageBoxImage.Error);
                        break;
                }
            }
        }

        /// <summary>
        /// Provided filter string is not valid. Filter string should contain a description of the filter, followed by a vertical bar and the filter pattern. Must also separate multiple filter description and pattern pairs by a vertical bar. Must separate multiple extensions in a filter pattern with a semicolon. Example: "Image files (*.bmp, *.jpg)|*.bmp;*.jpg|All files (*.*)|*.*"
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void OnCommandFileImport(object sender, ExecutedRoutedEventArgs e)
        {
            OpenFileDialog openFileDialog1 = new OpenFileDialog();
            openFileDialog1.Filter = StringHelpers.CreateFileFilter(
                Properties.Resources.OfxFileFilter,
                Properties.Resources.QfxFileFilter,
                Properties.Resources.QifFileFilter,
                Properties.Resources.XmlFileFilter,
                Properties.Resources.CsvFileFilter,
                Properties.Resources.MoneyFileFilter,
                Properties.Resources.AllFileFilter);
            openFileDialog1.FilterIndex = 1;
            openFileDialog1.RestoreDirectory = true;
            openFileDialog1.Multiselect = true;

            if (openFileDialog1.ShowDialog(this) == true)
            {
                int len = openFileDialog1.FileNames.Length;
                this.ShowProgress(0, len, 0, null);
                int count = 0;
                int totalTransactions = 0;

                Cursor saved = this.Cursor;
                this.Cursor = Cursors.Wait;
                try
                {
                    List<string> ofxFiles = new List<string>();
                    List<string> qifFiles = new List<string>();
                    List<string> csvFiles = new List<string>();
                    List<string> moneyFiles = new List<string>();

                    foreach (string file in openFileDialog1.FileNames)
                    {
                        string ext = System.IO.Path.GetExtension(file).ToLower();
                        this.ShowProgress(0, len, count, string.Format("Importing '{0}'", file));
                        try
                        {
                            switch (ext)
                            {
                                case ".qif":
                                    qifFiles.Add(file);
                                    break;
                                case ".ofx":
                                case ".qfx":
                                    ofxFiles.Add(file);
                                    break;
                                case ".xml":
                                    totalTransactions += this.ImportXml(file);
                                    break;
                                case ".csv":
                                    csvFiles.Add(file);

                                    break;
                                case ".db":
                                case ".mmdb":
                                    moneyFiles.Add(file);
                                    break;
                                default:
                                    MessageBoxEx.Show("Unrecognized file extension " + ext + ", expecting .qif, .ofx, .csv or .xml");
                                    break;
                            }
                        }
                        catch (Exception ex)
                        {
                            this.log.Error("Import Error", ex);
                            MessageBoxEx.Show(ex.Message, "Import Error", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                        }

                        if (qifFiles.Count > 0)
                        {
                            totalTransactions += this.ImportQif(qifFiles.ToArray());
                        }
                        if (ofxFiles.Count > 0)
                        {
                            totalTransactions += this.ImportOfx(ofxFiles.ToArray());
                        }
                        if (moneyFiles.Count > 0)
                        {
                            totalTransactions += this.ImportMoneyFile(moneyFiles.ToArray());
                        }
                        if (csvFiles.Count > 0)
                        {
                            foreach (var name in csvFiles)
                            {
                                totalTransactions += await this.ImportCsv(name);
                            }
                        }

                        count++;
                    }
                }
                finally
                {
                    this.Cursor = saved;
                }

                if (totalTransactions > 0)
                {
                    this.ShowProgress(0, len, -1, string.Format("Loaded {0} transactions", totalTransactions));
                }
                else
                {
                    this.ShowProgress(0, len, -1, null);
                }
            }
        }

        private string GetDatabaseDir()
        {
            if (this.databaseSettings != null)
            {
                return Path.GetDirectoryName(this.databaseSettings.SettingsFileName);
            }
            return null;
        }

        private async Task<int> ImportCsv(string fileName)
        {
            TabItem item = this.ShowDownloadTab();
            DownloadControl dc = item.Content as DownloadControl;
            CsvImportController importer = new CsvImportController(dc, this.myMoney, this.GetDatabaseDir(), this.cache);
            return await importer.ImportCsv(fileName);
        }

        private void OnCommandCanOpenContainingFolder(object sender, CanExecuteRoutedEventArgs e)
        {
            e.CanExecute = this.database != null ? System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(this.database.DatabasePath)) : false;
        }

        private void OnCommandOpenContainingFolder(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.database != null)
            {
                string path = this.database.DatabasePath;
                string dir = System.IO.Path.GetDirectoryName(path);
                if (System.IO.Directory.Exists(dir))
                {
                    int hr = NativeMethods.ShellExecute(IntPtr.Zero, "explore", dir, "", "", NativeMethods.SW_SHOWNORMAL);
                    return;
                }
            }
        }

        private readonly string FilterDgml = "DGML files (*.dgml)|*.dgml";

        private void OnCommandFileExportAccountMap(object sender, ExecutedRoutedEventArgs e)
        {
            SaveFileDialog saveFileDialog1 = new SaveFileDialog();
            saveFileDialog1.Filter = this.FilterDgml;
            saveFileDialog1.FilterIndex = 1;
            saveFileDialog1.RestoreDirectory = true;

            if (saveFileDialog1.ShowDialog(this) == true)
            {
                string fname = saveFileDialog1.FileName;

                Exporters ex = new Exporters();
                ex.ExportDgmlAccountMap(this.myMoney, fname);

                NativeMethods.ShellExecute(IntPtr.Zero, "edit", fname, "", null, 1);
            }
        }

        private void OnCommandFileExtensionAssociation(object sender, ExecutedRoutedEventArgs e)
        {
            try
            {
                string currentApplicationPath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                Walkabout.Configuration.FileAssociation.Associate(".qif", currentApplicationPath);
                Walkabout.Configuration.FileAssociation.Associate(".qfx", currentApplicationPath);
                Walkabout.Configuration.FileAssociation.Associate(".ofx", currentApplicationPath);
                Walkabout.Configuration.FileAssociation.Associate(".mmdb", currentApplicationPath);

                MessageBoxEx.Show("File type .qif, .qfx, .ofx and .mmdb are now associated with this application");
            }
            catch (Exception ex)
            {
                this.log.Error("Error changing file associations", ex);
                MessageBoxEx.Show(ex.Message, "Error changing file associations", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnCommandBackup(object sender, ExecutedRoutedEventArgs e)
        {
            SaveFileDialog fd = new SaveFileDialog();
            fd.Title = "Backup Location";
            string path = this.GetBackupPath();

            switch (this.database.DbFlavor)
            {
                case DbFlavor.SqlServer:
                    fd.Filter = Properties.Resources.SqlServerBackupFileFilter;
                    path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".dat");
                    break;
                case DbFlavor.SqlCE:
                    fd.Filter = Properties.Resources.MoneySQLCEFileFilter;
                    path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".sdf");
                    break;
                case DbFlavor.Sqlite:
                    fd.Filter = Properties.Resources.MoneySQLLiteFileFilter;
                    path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".mmdb");
                    break;
                case DbFlavor.Xml:
                    fd.Filter = Properties.Resources.XmlFileFilter;
                    path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".xml");
                    break;
                case DbFlavor.BinaryXml:
                    fd.Filter = Properties.Resources.BinaryXmlFileFilter;
                    path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".bxml");
                    break;
                default:
                    break;
            }

            fd.FileName = path;

            if (fd.ShowDialog(this) == true)
            {
                // todo: threading, progress feedback, & confirmation of success.
                try
                {
                    this.Cursor = Cursors.Wait;
                    TempFilesManager.DeleteFile(fd.FileName); // don't let it accumulate.                    
                    this.database.Backup(fd.FileName);
                    this.ShowMessage("Backed up to " + fd.FileName);
                }
                catch (Exception ex)
                {
                    this.log.Error("Backup Error", ex);
                    MessageBoxEx.Show(ex.Message, "Backup Error", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                finally
                {
                    this.Cursor = Cursors.Arrow;
                }
            }
        }

        private string GetBackupPath()
        {
            string path = (this.database != null) ? this.database.BackupPath : null;
            if (string.IsNullOrWhiteSpace(path))
            {
                string filename = "MyMoney";
                if (this.database.DatabasePath != null)
                {
                    filename = System.IO.Path.GetFileName(this.database.DatabasePath);
                }
                string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyMoney");
                string backupPath = System.IO.Path.Combine(folder, "Backups");
                if (!Directory.Exists(backupPath))
                {
                    Directory.CreateDirectory(backupPath);
                }
                path = Path.Combine(backupPath, filename);
            }
            return path;
        }

        private void OnCommandRevertChanges(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.dirty)
            {
                int changes = this.tracker.ChangeCount;
                if (MessageBoxEx.Show(string.Format("Are you sure you want to revert {0} changes", changes), "Revert Changes", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    this.DataContext = new MyMoney();
                    this.dirty = false;
                    this.BeginLoadDatabase();
                }
            }
        }

        private void OnCommandCanRevert(object sender, CanExecuteRoutedEventArgs e)
        {
            e.CanExecute = this.dirty;
            e.Handled = true;
        }

        private void OnCommandCanExecuteAddUser(object sender, CanExecuteRoutedEventArgs e)
        {
            e.CanExecute = this.database is SqlServerDatabase;
        }

        private void OnCommandFileAddUser(object sender, ExecutedRoutedEventArgs e)
        {
            SqlServerDatabase realDb = this.database as SqlServerDatabase;
            if (realDb != null)
            {
                AddLoginDialog dialog = new AddLoginDialog();
                dialog.Database = realDb;
                dialog.Owner = this;
                if (dialog.ShowDialog() == false)
                {
                    return;
                }
            }
        }

        private void OnCommandFileExit(object sender, ExecutedRoutedEventArgs e)
        {
            this.Close();
        }

        private void OnCommandViewSecurities(object sender, ExecutedRoutedEventArgs e)
        {
            this.ViewSecurities();
        }

        private SecuritiesView ViewSecurities()
        {
            this.SaveViewStateOfCurrentView();
            bool initialized = this.cacheViews.ContainsKey(typeof(SecuritiesView));
            SecuritiesView view = this.SetCurrentView<SecuritiesView>();
            if (!initialized)
            {
                view.SecurityNavigated -= this.OnSecurityNavigated;
                view.SecuritySelected -= this.OnSecuritySelected;
                view.SecurityNavigated += this.OnSecurityNavigated;
                view.SecuritySelected += this.OnSecuritySelected;
            }
            // first time view creation misses the events.
            this.OnSecuritySelected(this, new SecuritySelectionEventArgs(view.SelectedSecurity));            
            return view;
        }

        private async void OnSecuritySelected(object sender, SecuritySelectionEventArgs e)
        {
            this.SetChartsDirty();

            this.StockGraph.Generator = null;
            if (e.Security != null)
            {
                var history = await this.quotes.GetCachedHistory(e.Security.Symbol);
                if (history != null)
                {
                    this.StockGraph.Generator = new SecurityGraphGenerator(history, e.Security);
                }
            }
        }

        private void OnSecurityNavigated(object sender, SecuritySelectionEventArgs e)
        {
            TransactionsView view = this.TransactionView;
            view.ViewTransactionsForSecurity(e.Security, view.SelectedRowId);
        }

        private void OnCommandViewViewAliases(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            this.SetCurrentView<AliasesView>();
        }

        private void OnCommandViewCurrencies(object sender, ExecutedRoutedEventArgs e)
        {
            this.SaveViewStateOfCurrentView();
            this.SetCurrentView<CurrenciesView>();
        }


        private void OnCommandViewOptions(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.database != null)
            {
                this.AppSettingsPanel.Password = this.database.Password;
            }

            this.AppSettingsPanel.SetSite(this);
            WpfHelper.Flyout(this.AppSettingsPanel);
        }

        private void OnCommandToggleTheme(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.settings.Theme == "Light")
            {
                this.settings.Theme = "Dark";
            }
            else
            {
                this.settings.Theme = "Light";
            }
        }

        private void OnAppSettingsPanelClosed(object sender, EventArgs e)
        {
            var newPassword = this.AppSettingsPanel.Password;
            if (this.database != null && this.database.Password != newPassword)
            {
                try
                {
                    if (this.database != null)
                    {
                        this.database.Password = newPassword;
                    }
                    DatabaseSecurity.SaveDatabasePassword(this.database.DatabasePath, this.database.Password);
                }
                catch (Exception ex)
                {
                    this.log.Error("Error changing password on database", ex);
                    MessageBoxEx.Show(ex.Message, "Error changing password on database", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void OnSynchronizeOnlineAccounts(object sender, ExecutedRoutedEventArgs e)
        {
            this.TransactionView.Commit();
            List<OnlineAccount> list = new List<OnlineAccount>();
            foreach (OnlineAccount oa in this.myMoney.OnlineAccounts.Items)
            {
                if (oa.Ofx != null && oa.Ofx.Length > 0 &&
                    oa.UserId != null && oa.UserId.Length > 0 &&
                    oa.Password != null && oa.Password.Length > 0)
                {
                    list.Add(oa);
                }
            }
            if (list.Count == 0)
            {
                TabItem item = this.ShowDownloadTab();
                DownloadControl dc = item.Content as DownloadControl;

                DownloadData f = new DownloadData(null, "Error", "");
                f.Message = @"You have not configured any online account to synchronize with. See Online -> Download Accounts...";
                f.IsError = true;
                f.IsDownloading = false;
                var data = new ThreadSafeObservableCollection<DownloadData>();
                data.Add(f);
                dc.DownloadEventTree.ItemsSource = data;
                return;
            }
            this.DoSync(list);
        }

        private void CanSynchronizeOnlineAccounts(object sender, CanExecuteRoutedEventArgs e)
        {
            e.CanExecute = !this.isSynchronizing;
            e.Handled = true;
        }

        private void OnCommandUpdateSecurities(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.quotes != null)
            {
                this.quotes.UpdateQuotes(true);
                this.settings.LastStockRequest = DateTime.Today;
            }
        }

        private void CanUpdateSecurities(object sender, CanExecuteRoutedEventArgs e)
        {
            e.CanExecute = this.quotes != null && !this.quotes.Busy;
        }

        private void OnCommandShowLastUpdate(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.database != null)
            {
                FreeStyleQueryDialog dialog = new FreeStyleQueryDialog(this.myMoney, this.database);
                dialog.Query = this.database.GetLog();
                dialog.Show();
            }
        }


        private void OnCommandViewHelp(object sender, ExecutedRoutedEventArgs e)
        {
            InternetExplorer.OpenUrl(IntPtr.Zero, "https://moneytools.github.io/MyMoney.Net/");
        }

        private void OnCommandAddSampleData(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.myMoney.Transactions.Count > 0)
            {
                if (MessageBoxEx.Show("You already have some data, are you sure you want to add lots of additional sample data?", "Add Sample Data", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            var stockQuotes = this.GetStockQuotePath();
            if (string.IsNullOrEmpty(stockQuotes))
            {
                MessageBoxEx.Show("Please create a database first", "Add Sample Data Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            SampleDatabase sample = new SampleDatabase(this.myMoney, this.quotes, stockQuotes);
            sample.Create();

            this.toolBox.Selected = this.accountsControl;
            Account a = this.myMoney.Accounts.GetFirstAccount();
            this.accountsControl.OnAccountsChanged(this, new ChangeEventArgs(a, null, ChangeType.Inserted)); // trigger early rebind so we can select it
            this.accountsControl.SelectedAccount = a;
            this.OnSelectionChangeFor_Account(this, EventArgs.Empty);
            this.UpdateCharts();
        }

        private void MenuExportSampleData_Click(object sender, RoutedEventArgs e)
        {
            string temp = Path.Combine(Path.GetTempPath(), "SampleData.xml");
            var stockQuotes = this.GetStockQuotePath();
            if (string.IsNullOrEmpty(stockQuotes))
            {
                MessageBoxEx.Show("Please create a database first", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            SampleDatabase sample = new SampleDatabase(this.myMoney, this.quotes, stockQuotes);
            sample.Export(temp);
            InternetExplorer.OpenUrl(IntPtr.Zero, temp);
        }

        private void OnCommandTroubleshootCheckTransfer(object sender, ExecutedRoutedEventArgs e)
        {
            this.TransactionView.CheckTransfers();
        }


        private void MenuFixSplits_Click(object sender, RoutedEventArgs e)
        {
            List<Transaction> list = new List<Transaction>();

            foreach (Transaction t in this.myMoney.Transactions.GetAllTransactions())
            {
                // Fix up for previous bug where we didn't delete splits properly.
                if (t.Category != this.myMoney.Categories.Split && t.IsSplit)
                {
                    if (t.Category != null)
                    {
                        string separator = (!string.IsNullOrEmpty(t.Memo)) ? ", " : string.Empty;
                        t.Memo += separator + " Had category " + t.Category.Name;
                    }
                    t.Category = this.myMoney.Categories.Split;
                    list.Add(t);
                }
            }

            if (list.Count > 0)
            {
                MessageBoxEx.Show("Fixed " + list.Count + " transactions that still have splits", "Check Splits", MessageBoxButton.OK, MessageBoxImage.Error);
                TransactionsView view = this.TransactionView;
                view.ViewTransactions(list);
            }
            else
            {
                MessageBoxEx.Show("Your splits are all good", "Check Splits", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }


        private void MenuRemoveDuplicateSecurities_Click(object sender, RoutedEventArgs e)
        {
            int removed = this.myMoney.RemoveDuplicateSecurities();
            MessageBoxEx.Show("Removed " + removed + " duplicate securities", "Removed Duplicate Securities", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void MenuRemoveDuplicatePayees_Click(object sender, RoutedEventArgs e)
        {
            int removed = this.myMoney.RemoveDuplicatePayees();
            MessageBoxEx.Show("Removed " + removed + " duplicate payees", "Removed Duplicate Payees", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void MenuGCCollect_Click(object sender, RoutedEventArgs e)
        {
            GC.Collect();
        }

        private void MenuEnvironment_Click(object sender, RoutedEventArgs e)
        {
            StringBuilder sb = new StringBuilder();
            var variables = Environment.GetEnvironmentVariables();
            foreach (var key in variables.Keys)
            {
                var value = variables[key];
                sb.AppendLine($"{key}={value}");
            }
            MessageBoxEx.Show("Click Details to see process environment variables...", "Environment", sb.ToString(), MessageBoxButton.OK, MessageBoxImage.Information);
        }

        #endregion

        #region ONLINE

        private void OnAccountsPanelShowTransfers(object sender, ChangeEventArgs e)
        {
            this.ShowTransfers((Account)e.Item);
        }

        private void OnAccountsPanelSyncAccount(object sender, ChangeEventArgs e)
        {
            this.SyncAccount((Account)e.Item);
        }

        public void SyncAccount(Account a)
        {
            if (a.OnlineAccount == null)
            {
                MessageBoxEx.Show("This account has no online account information associated with it.  You can associate online account information using the Account Properties dialog.", "Synchronization Error", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            List<OnlineAccount> accounts = new List<OnlineAccount>();
            accounts.Add(a.OnlineAccount);
            this.DoSync(accounts);
        }

        private bool isSynchronizing;

        private void DoSync(List<OnlineAccount> accounts)
        {
            this.isSynchronizing = true;
            try
            {
                this.accountsControl.MenuSync.IsEnabled = false;
                TabItem item = this.ShowDownloadTab();
                this.ofxController.BeginDownload(this.myMoney, accounts);
            }
            finally
            {
                this.isSynchronizing = false;
            }
            this.accountsControl.MenuSync.IsEnabled = true;
        }

        private void OnCommandDownloadAccounts(object sender, ExecutedRoutedEventArgs e)
        {
            Account temp = new Account();
            temp.Type = AccountType.Checking;
            OnlineAccountDialog od = new OnlineAccountDialog(this.myMoney, temp, this);
            od.Owner = this;
            od.ShowDialog();
        }

        #endregion

        #region IStatusService Members

        public void ShowMessage(string text)
        {
            if (NativeMethods.TickCount < this.loadTime + 3000)
            {
                return;
            }
            this.InternalShowMessage(text);
        }
        public void ShowOutput(string text)
        {
            UiDispatcher.BeginInvoke(new Action(() =>
            {
                this.OutputView.AppendText(text);
            }));
        }

        private DateTime skipMessagesUntil = DateTime.MinValue;

        public void InternalShowMessage(string text)
        {
            if (DateTime.Now < this.skipMessagesUntil)
            {
                return;
            }
            UiDispatcher.BeginInvoke(new Action(() =>
            {
                this.ShowMessageUIThread(text);
            }));
        }

        private void ShowMessageUIThread(string text)
        {
            this.StatusMessage.Content = text;
        }

        public void ShowProgress(int min, int max, int value)
        {
            UiDispatcher.BeginInvoke(new Action(() =>
            {
                this.ShowProgress(min, max, value, null);
            }));
        }

        public void ShowProgress(string message, int min, int max, int value)
        {
            UiDispatcher.BeginInvoke(new Action(() =>
            {
                this.ShowProgress(min, max, value, message);
            }));
        }

        private void ShowProgress(int min, int max, int value, string msg)
        {
            this.ProgressBar.Minimum = min;
            this.ProgressBar.Maximum = max;
            if (value > 0)
            {
                this.ProgressBar.Visibility = System.Windows.Visibility.Visible;
                this.ProgressBar.Value = value;
            }
            else
            {
                this.ProgressBar.Visibility = System.Windows.Visibility.Hidden;
            }
            if (msg != null)
            {
                this.ProgressPrompt.Text = msg;
            }
            else
            {
                this.ProgressPrompt.Text = string.Empty;
            }
        }

        public void ClearStatus()
        {
            this.StatusMessage.Content = string.Empty;
        }

        private ChangeListRequest changeList;

        /// <summary>
        ///  Check if version has changed, and if so show version update info.
        /// </summary>
        private void CheckLastVersion()
        {
            this.changeList = new ChangeListRequest(this.settings);
            this.changeList.Completed += new EventHandler<SetupRequestEventArgs>(this.OnChangeListRequestCompleted);
            this.changeList.BeginGetChangeList(DownloadSite);
        }

        private void OnChangeListRequestCompleted(object sender, SetupRequestEventArgs e)
        {
            XDocument changes = e.Changes;
            if (changes != null && e.NewVersionAvailable)
            {
                this.ButtonShowUpdateInfoCaption.Text = "View Updates";
                this.ButtonShowUpdateInfo.Visibility = System.Windows.Visibility.Visible;
            }

            // and see if we just installed a new version.
            string exe = ProcessHelper.MainExecutable;
            DateTime lastWrite = File.GetLastWriteTime(exe);
            bool firstRun = false;
            bool.TryParse(Environment.GetEnvironmentVariable("ClickOnce_IsFirstRun"), out firstRun);
            if (firstRun || lastWrite > this.settings.LastExeTimestamp)
            {
                string previous = this.settings.ExeVersion;
                this.settings.ExeVersion = NativeMethods.GetFileVersion(exe);
                this.settings.LastExeTimestamp = lastWrite;
                this.ShowChangeInfo(previous, changes, e.NewVersionAvailable);
            }

            if (changes != null)
            {
                Task.Run(() => this.SaveCachedChangeList(changes));
            }

        }

        private string GetMinimumVersion(string version1, string version2)
        {
            if (Version.TryParse(version1, out Version v1) && Version.TryParse(version2, out Version v2) && v1 > v2)
            {
                return version2;
            }
            return version1;
        }

        private void OnButtonShowUpdateInfoClick(object sender, RoutedEventArgs e)
        {
            // we found a new version online, so show the details about what's in it.
            this.ShowChangeInfo(this.settings.ExeVersion, this.changeList.Changes, true);
        }

        private void ShowChangeInfo(string previousVersion, XDocument changeList, bool installButton)
        {
            previousVersion = this.GetMinimumVersion(previousVersion, this.settings.ExeVersion);

            if (changeList == null)
            {
                changeList = this.GetCachedChangeList();
            }
            if (changeList != null)
            {
                this.SaveViewStateOfCurrentView();
                FlowDocumentView view = this.SetCurrentView<FlowDocumentView>();
                view.SetValue(System.Windows.Automation.AutomationProperties.AutomationIdProperty, "ReportUpdates");
                HelpService.SetHelpKeyword(view, "Basics/Updates/");
                ChangeInfoReport report = new ChangeInfoReport()
                {
                    InstallButton = installButton,
                    PreviousVersion = previousVersion,
                    Document = changeList,
                    ServiceProvider = this
                };
                this.OnReportCreated(this, report);
                _ = view.Generate(report);
            }
        }

        private void OnInstallButtonClick(object sender, EventArgs e)
        {
            if (!this.SaveIfDirty("Save your changes before installing new version?", null))
            {
                return;
            }

            var url = Environment.GetEnvironmentVariable("ClickOnce_UpdateLocation");
            if (string.IsNullOrEmpty(url))
            {
                url = DefaultInstallUrl;
            }

            InternetExplorer.OpenUrl(IntPtr.Zero, new Uri(url));
            this.Close();
        }

        private string ChangeListCachePath
        {
            get { return Path.Combine(System.IO.Path.GetTempPath(), "MyMoney", "changes.xml"); }
        }

        private void SaveCachedChangeList(XDocument doc)
        {
            var fileName = this.ChangeListCachePath;
            var dir = Path.GetDirectoryName(fileName);
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            doc.Save(fileName);
        }

        private XDocument GetCachedChangeList()
        {
            try
            {
                var fileName = this.ChangeListCachePath;
                if (File.Exists(fileName))
                {
                    XDocument doc = XDocument.Load(fileName);
                    return doc;
                }
            }
            catch (Exception ex)
            {
                this.log.Error("Internal error parsing Walkabout.Setup.changes.xml", ex);
            }

            return null;
        }

        private void OnCommandViewChanges(object sender, ExecutedRoutedEventArgs e)
        {
            this.ShowChangeInfo(this.settings.ExeVersion, null, false);
        }


        private void OnFind(object sender, ExecutedRoutedEventArgs e)
        {
            this.CurrentView.FocusQuickFilter();
        }

        #endregion

        #region Window Events

        private void Grid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // BUG BUG The user control is not getting resize automatically so we need to help it out
            this.toolBox.Width = e.NewSize.Width;
        }

        bool closed;


        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);

            if (!this.SaveIfDirty())
            {
                e.Cancel = true;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            this.closed = true;
            base.OnClosed(e);
            this.CleanupStockQuoteManager();

            if (this.exchangeRates != null)
            {
                this.exchangeRates.Dispose();
            }

            this.StopTracking();

            this.delayedActions.CancelAll();

            using (this.attachmentManager)
            {
            }
            try
            {
                if (this.HasDatabase)
                {
                    this.SaveConfig();
                }
            }
            catch (Exception ex)
            {
                this.log.Error("SaveConfig failed", ex);
            }

            TempFilesManager.Shutdown();

            this.importWatcher.Changed -= new FileSystemEventHandler(this.OnImportFolderContentHasChanged);
            this.importWatcher.EnableRaisingEvents = false;
            this.importWatcher = null;

            using (this.reportHandler)
            {
                // dispose report handler!
            }
        }

        private void CleanupStockQuoteManager()
        {
            using (this.quotes)
            {
                if (this.quotes != null)
                {
                    this.quotes.DownloadComplete -= new EventHandler<EventArgs>(this.OnStockDownloadComplete);
                    this.quotes.HistoryAvailable -= this.OnStockQuoteHistoryAvailable;
                    this.quotes = null;
                }
            }
        }

        private void OnCommandHelpAbout(object sender, ExecutedRoutedEventArgs e)
        {
            string version;
            GC.Collect();
            if (ApplicationDeployment.IsNetworkDeployed)
            {
                version = ApplicationDeployment.CurrentDeployment.CurrentVersion.ToString();
            }
            else
            {
                version = this.GetType().Assembly.GetName().Version.ToString();
            }
            var msg = string.Format("MyMoney, Version {0}\r\n\r\nData provided by TwelveData, Massive, fastforex.io and MarketStack", version);
            MessageBoxEx.Show(msg, "About", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OnStockQuoteServiceOptions(object sender, ExecutedRoutedEventArgs e)
        {
            if (this.quotes != null)
            {
                OnlineServiceDialog d = new OnlineServiceDialog();
                d.Owner = this;
                d.ServiceProvider = this;
                d.StockQuoteManager = this.quotes;
                if (d.ShowDialog() == true)
                {
                    // service may have changed, so update our persistent settings and 
                    // update the stock quote service to use it.
                    var settings = d.Settings;
                    this.settings.StockServiceSettings = settings;                    
                    this.quotes.ServiceSettings = settings;
                    this.quotes.UpdateQuotes();
                    this.UpdateCurrencyRates();                    
                }
            }
        }

        #endregion

        #region Report Events

        /// <summary>
        /// This class breaks the circular dependency between reports and this MainWindow by inserting
        /// the window as a weak reference.  This way reports will be garbage collected properly.
        /// </summary>
        class ReportEventHandler : IDisposable
        {
            WeakReference<MainWindow> windowRef;
            IReport report;

            internal ReportEventHandler(MainWindow window, IReport e)
            {
                this.windowRef = new WeakReference<MainWindow>(window);
                this.report = e;

                var view = window.GetOrCreateView<FlowDocumentView>();
                view.PreviewMouseLeftButtonUp -= this.OnFlowViewPreviewMouseLeftButtonUp;
                view.PreviewMouseLeftButtonUp += this.OnFlowViewPreviewMouseLeftButtonUp;
                view.Unloaded += (s, e) =>
                {
                    view.PreviewMouseLeftButtonUp -= this.OnFlowViewPreviewMouseLeftButtonUp;
                };

                if (e is NetWorthReport report)
                {
                    report.SecurityDrillDown -= this.OnReportDrillDown;
                    report.CashBalanceDrillDown -= this.OnReportCashDrillDown;
                    report.SecurityDrillDown += this.OnReportDrillDown;
                    report.CashBalanceDrillDown += this.OnReportCashDrillDown;
                }
                else if (e is FutureBillsReport bills)
                {
                    bills.PayeeSelected -= this.OnReportPayeeSelected;
                    bills.CategorySelected -= this.OnReportCategorySelected;
                    bills.PayeeSelected += this.OnReportPayeeSelected;
                    bills.CategorySelected += this.OnReportCategorySelected;
                }
                else if (e is AccountSummaryReport asr)
                {
                    asr.SelectAccount -= this.OnReportSelectAccount;
                    asr.SelectAccount += this.OnReportSelectAccount;
                }
                else if (e is PortfolioReport portfolio)
                {
                    portfolio.DrillDown -= this.OnReportDrillDown;
                    portfolio.DrillDown += this.OnReportDrillDown;
                }
                else if (e is ChangeInfoReport changes)
                {
                    changes.InstallButtonClick -= this.OnInstallButtonClick;
                    changes.InstallButtonClick += this.OnInstallButtonClick;
                }
            }

            private void OnReportSelectAccount(object sender, Account e)
            {
                if (windowRef.TryGetTarget(out MainWindow target))
                {
                    target.accountsControl.SelectedAccount = e;
                    target.OnSelectionChangeFor_Account(this, EventArgs.Empty);
                }
            }

            private void OnFlowViewPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
            {
                if (windowRef.TryGetTarget(out MainWindow target))
                {
                    this.report.OnMouseLeftButtonClick(sender, e);
                }
            }

            private void OnReportDrillDown(object sender, SecurityGroup e)
            {
                if (windowRef.TryGetTarget(out MainWindow target))
                {
                    target.OnReportDrillDown(sender, e);
                }
            }

            private void OnReportCashDrillDown(object sender, AccountGroup e)
            {
                if (windowRef.TryGetTarget(out MainWindow target))
                {
                    target.OnReportCashDrillDown(sender, e);
                }
            }

            private void OnReportCategorySelected(object sender, Category c)
            {
                if (windowRef.TryGetTarget(out MainWindow target))
                {
                    target.OnReportCategorySelected(sender, c);
                }
            }

            private void OnReportPayeeSelected(object sender, Payee p)
            {
                if (windowRef.TryGetTarget(out MainWindow target))
                {
                    target.OnReportPayeeSelected(sender, p);
                }
            }

            private void OnInstallButtonClick(object sender, EventArgs e)
            {
                if (windowRef.TryGetTarget(out MainWindow target))
                {
                    target.OnInstallButtonClick(sender, e);
                }
            }

            protected virtual void Dispose(bool disposing)
            {
                if (this.windowRef != null && windowRef.TryGetTarget(out MainWindow window))
                {
                    var view = window.GetOrCreateView<FlowDocumentView>();
                    view.PreviewMouseLeftButtonUp -= this.OnFlowViewPreviewMouseLeftButtonUp;
                }

                if (this.report != null)
                {
                    var report = this.report;

                    if (report is NetWorthReport networth)
                    {
                        networth.SecurityDrillDown -= this.OnReportDrillDown;
                        networth.CashBalanceDrillDown -= this.OnReportCashDrillDown;
                    }
                    else if (report is FutureBillsReport bills)
                    {
                        bills.PayeeSelected -= this.OnReportPayeeSelected;
                        bills.CategorySelected -= this.OnReportCategorySelected;
                    }
                    else if (report is AccountSummaryReport asr)
                    {
                        asr.SelectAccount -= this.OnReportSelectAccount;
                    }
                    else if (report is PortfolioReport portfolio)
                    {
                        portfolio.DrillDown -= this.OnReportDrillDown;
                    }
                    else if (report is ChangeInfoReport changes)
                    {
                        changes.InstallButtonClick -= this.OnInstallButtonClick;
                    }
                }
                using (this.report)
                {
                    this.report = null;
                }
                this.windowRef = null;
            }

            // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
            ~ReportEventHandler()
            {
                // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
                this.Dispose(disposing: false);
            }

            public void Dispose()
            {
                // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
                this.Dispose(disposing: true);
                GC.SuppressFinalize(this);
            }
        }

        #endregion

    }
}
