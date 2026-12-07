using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Walkabout.Data;
using Walkabout.Ofx;
using Walkabout.StockQuotes;
using Walkabout.Utilities;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App;

/// <summary>
/// Main window: opens a .mmdb file and shows a sidebar (accounts, categories, payees, securities) and the transactions
/// of what is picked there, editable. Changes stay in memory until saved.
/// </summary>
public partial class MainWindow : Window, IStatusService
{
    private MoneyData? money;
    private SqliteDatabase? database;
    private Walkabout.Attachments.AttachmentManager? attachments;
    private Walkabout.Attachments.StatementManager? statements;
    private readonly Dictionary<Account, string> accountNames = [];
    private bool dirty;
    private bool closeConfirmed;

    /// <summary>Creates the window, and opens <paramref name="fileToOpen"/> once shown when given.</summary>
    public MainWindow(string? fileToOpen)
    {
        this.InitializeComponent();
        this.SaveButton.HotKey = new KeyGesture(Key.S, this.CommandModifiers);
        this.MenuSave.InputGesture = new KeyGesture(Key.S, this.CommandModifiers);
        this.MenuOpen.InputGesture = new KeyGesture(Key.O, this.CommandModifiers);
        this.MenuOpen.HotKey = this.MenuOpen.InputGesture;
        this.MenuFind.InputGesture = new KeyGesture(Key.F, this.CommandModifiers);
        this.MenuFind.HotKey = this.MenuFind.InputGesture;
        this.WireSidebar();
        this.LoadRecentFiles();
        this.Closing += this.OnClosing;
        this.Closed += (_, _) => this.attachments?.Stop();
        if (fileToOpen != null)
        {
            this.Opened += async (_, _) => await this.OpenFileAsync(fileToOpen);
        }
    }

    /// <summary>Required by the XAML previewer.</summary>
    public MainWindow() : this(null) { }

    /// <summary>Cmd on macOS, Ctrl elsewhere.</summary>
    private KeyModifiers CommandModifiers => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    // ---------------------------------------------------------------- opening

    /// <summary>Lets the user pick a MyMoney database and opens it.</summary>
    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (!await this.ConfirmDiscardOrSaveAsync())
        {
            return;
        }
        IReadOnlyList<IStorageFile> files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open MyMoney database",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("MyMoney database") { Patterns = ["*.mmdb"] }],
        });
        string? path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path != null)
        {
            await this.OpenFileAsync(path);
        }
    }

    /// <summary>Loads <paramref name="path"/> on a background thread, then shows its accounts with fresh balances.</summary>
    private async Task OpenFileAsync(string path)
    {
        this.EndBalancing(balanced: false, hasStatement: false);
        this.ShowMessage($"Opening {path}…");
        try
        {
            SqliteDatabase database = new SqliteDatabase { DatabasePath = Path.GetFullPath(path) };
            MoneyData? loaded = await Task.Run(() =>
            {
                database.Create();
                // upgrading rewrites the file: leave that to an explicit, confirmed action later
                return database.UpgradeRequired ? null : database.Load(this);
            });
            if (loaded == null)
            {
                this.ShowMessage("This file uses an older format and needs an upgrade, which this app cannot do yet.");
                return;
            }
            await UpdateBalancesAsync(loaded);

            if (this.money != null)
            {
                this.money.Changed -= this.OnMoneyChanged;
                this.money.Accounts.Changed -= this.OnAccountsChanged;
            }
            this.money = loaded;
            this.database = database;
            loaded.Changed += this.OnMoneyChanged;
            this.StartAttachments(loaded, database.DatabasePath);
            this.SetDirty(false);

            this.FileText.Text = database.DatabasePath;
            // past prices come from the quote history the WPF app downloads next to the file
            string quotes = Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "StockQuotes");
            this.downloadLog = DownloadLog.Load(quotes).Item1;
            this.stockSecurity = null;
            this.ClearHistory();
            this.chartFiscalYearStart = null;
            this.Transactions.QuoteCache = new StockQuoteCache(loaded, this.downloadLog);
            this.Transactions.Money = loaded;
            this.MenuReports.IsEnabled = true;
            this.MenuImport.IsEnabled = true;
            // copies of imported OFX files go next to the database, as in WPF
            OfxRequest.OfxLogPath = Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "Logs");
            this.ShowTransactions();
            this.Accounts.Money = loaded;
            this.Categories.Money = loaded;
            this.Payees.Money = loaded;
            this.SecuritiesList.Money = loaded;
            this.SecuritiesPane.Money = loaded;
            this.CurrenciesPane.Money = loaded;
            this.AliasesPane.Money = loaded;
            this.LoansPane.Money = loaded;
            this.RentPaymentsPane.Money = loaded;
            this.Rentals.Money = loaded;
            this.ApplyFileSettings();
            this.MenuViewSecurities.IsEnabled = this.MenuViewCurrencies.IsEnabled = this.MenuViewAliases.IsEnabled = this.MenuViewRentals.IsEnabled = true;
            this.MenuEdit.IsEnabled = true;
            this.MenuSaveAs.IsEnabled = true;
            this.MenuOpenContainingFolder.IsEnabled = true;
            this.RememberOpenedFile(database.DatabasePath);
            this.ShowMessage($"{loaded.Accounts.Count} accounts, {loaded.Transactions.Count} transactions");
            // as WPF does after loading: offer to show transfers whose other side is missing
            await this.CheckTransfersAsync();
        }
        catch (Exception ex)
        {
            this.ShowMessage($"Could not open {path}: {ex.Message}");
        }
    }

    /// <summary>The attachment folder WPF keeps next to <paramref name="databasePath"/>: <c>&lt;name&gt;.Attachments</c>.</summary>
    public static string AttachmentFolder(string databasePath) =>
        Path.Combine(Path.GetDirectoryName(databasePath)!, Path.GetFileNameWithoutExtension(databasePath) + ".Attachments");

    /// <summary>The statements folder WPF keeps next to <paramref name="databasePath"/>: <c>&lt;name&gt;.Statements</c>.</summary>
    public static string StatementsFolder(string databasePath) =>
        Path.Combine(Path.GetDirectoryName(databasePath)!, Path.GetFileNameWithoutExtension(databasePath) + ".Statements");

    /// <summary>
    /// Keeps the files WPF keeps beside the database in step with the data, as WPF does while a file is open: the
    /// attachment manager (attachments follow a renamed account and go with deleted transactions; the attachment
    /// flags are refreshed from the folder) and, for statements, the folder of a renamed account. Unlike WPF, opening
    /// a file creates neither folder.
    /// </summary>
    private void StartAttachments(MoneyData loaded, string databasePath)
    {
        this.attachments?.Stop();
        this.attachments = new Walkabout.Attachments.AttachmentManager(loaded) { AttachmentDirectory = AttachmentFolder(databasePath) };
        this.attachments.Start();
        this.Transactions.Attachments = this.attachments;
        this.Transactions.StatementPath = (a, date) => this.statements?.GetStatementFullPath(a, date);
        this.statements = new Walkabout.Attachments.StatementManager(loaded) { StatementsDirectory = StatementsFolder(databasePath) };
        this.LoadStatements();
        this.accountNames.Clear();
        foreach (Account a in loaded.Accounts.GetAccounts())
        {
            this.accountNames[a] = a.Name;
        }
        loaded.Accounts.Changed += this.OnAccountsChanged;
    }

    /// <summary>A renamed account's statements folder takes the new name (WPF's StatementManager.OnRenameAccountFolder).</summary>
    private void OnAccountsChanged(object? sender, ChangeEventArgs args)
    {
        for (ChangeEventArgs? e = args; e != null; e = e.Next)
        {
            if (e.Item is not Account a)
            {
                continue;
            }
            if (e.ChangeType == ChangeType.Changed && e.Name == "Name"
                && this.accountNames.TryGetValue(a, out string? oldName) && oldName != a.Name)
            {
                try
                {
                    this.statements?.OnRenameAccountFolder(a, oldName);
                    this.LoadStatements(); // the account's statements are now under its new name
                }
                catch (Exception ex)
                {
                    this.ShowMessage($"Could not rename the statements folder of {a.Name}: {ex.Message}");
                }
            }
            this.accountNames[a] = a.Name;
        }
    }

    /// <summary>Recomputes every account balance, as the WPF app does after loading.</summary>
    private static async Task UpdateBalancesAsync(MoneyData money)
    {
        money.BeginUpdate(money);
        try
        {
            CostBasisCalculator calculator = new CostBasisCalculator(money, DateTime.Now);
            foreach (Account account in money.Accounts.GetAccounts())
            {
                if (account.Type != AccountType.Loan)
                {
                    await money.Rebalance(calculator, account);
                }
            }
        }
        finally
        {
            money.EndUpdate();
        }
    }

    // ---------------------------------------------------------------- sidebar

    /// <summary>The sidebar sections, top to bottom, with the row each one sits in.</summary>
    private Expander[] Sections => [this.AccountsSection, this.CategoriesSection, this.PayeesSection, this.SecuritiesSection, this.RentalsSection, this.BalanceSection];

    /// <summary>Keeps one section open at a time and gives it the sidebar's spare height.</summary>
    private void OnSectionExpanded(object? sender, RoutedEventArgs e)
    {
        if (sender is not Expander opened || this.Sections.Any(section => section == null))
        {
            return; // still loading the markup
        }
        for (int row = 0; row < this.Sections.Length; row++)
        {
            Expander section = this.Sections[row];
            if (section != opened)
            {
                section.IsExpanded = false;
            }
            this.Sidebar.RowDefinitions[row].Height = section == opened ? GridLength.Star : GridLength.Auto;
        }
        // lists are refreshed when shown, so new payees, categories and securities appear
        if (opened == this.CategoriesSection)
        {
            this.Categories.Refresh();
        }
        else if (opened == this.PayeesSection)
        {
            this.Payees.Refresh();
        }
        else if (opened == this.SecuritiesSection)
        {
            this.SecuritiesList.Refresh();
        }
        else if (opened == this.RentalsSection)
        {
            this.Rentals.Refresh();
        }
        else if (opened == this.BalanceSection)
        {
            // the balance panel needs no refresh
        }
        else
        {
            this.Accounts.Refresh();
        }
    }

    private void WireSidebar()
    {
        this.Accounts.Selected += account =>
        {
            if (!(this.Transactions.IsVisible && this.Transactions.Account == account && account.Type != AccountType.Loan))
            {
                this.ShowAccount(account);
            }
        };
        this.Accounts.SelectionCleared += () => this.ShowTransactions().Clear();
        this.Accounts.HasCsvMapping = account => this.money != null && Importing.FileImport.HasCsvMap(this.DatabaseFolder, account);
        this.Accounts.FiscalYearStart = () =>
        {
            try
            {
                return this.database != null ? DatabaseSettings.LoadFrom(this.database).FiscalYearStart : 0;
            }
            catch (Exception)
            {
                return 0; // an unreadable settings file means the default: January
            }
        };
        this.Accounts.BalanceRequested += this.BalanceAccount;
        this.Accounts.ViewTransfersRequested += account =>
        {
            if (this.money != null)
            {
                // the list is no longer the account's: nothing stays selected, so picking the account shows it again
                this.Accounts.SelectedAccount = null;
                this.ShowTransactions().ShowList("Transfers to " + account.Name, this.money.Transactions.FindTransfersToAccount(account));
            }
        };
        this.Accounts.ImportCsvRequested += async account => await this.PickAndImportCsvAsync(account);
        this.Accounts.EditCsvMappingRequested += account =>
        {
            if (this.money != null && Importing.FileImport.EditCsvMap(this.money, account, this.DatabaseFolder, this.Transactions.QuoteCache))
            {
                this.ShowMessage($"Saved the CSV mapping of {account.Name}");
            }
        };
        this.Accounts.AccountChanged += account =>
        {
            if (account.Type == AccountType.Loan)
            {
                this.LoansPane.ShowAccount(account);
            }
            else
            {
                this.Transactions.Refresh();
            }
        };
        // a list refreshed (when its section opens) selects its item again: what is already shown is left as it is
        this.Categories.Selected += category =>
        {
            if (!this.IsShowing(category))
            {
                this.ShowTransactions().ShowCategory(category);
            }
        };
        this.Payees.Selected += payee =>
        {
            if (!this.IsShowing(payee))
            {
                this.ShowTransactions().ShowPayee(payee);
            }
        };
        this.SecuritiesList.Selected += security =>
        {
            if (!this.IsShowing(security))
            {
                this.ShowTransactions().ShowSecurity(security);
            }
        };
        this.Transactions.Message += this.ShowMessage;
        this.Transactions.SecuritySelected += (_, security) => this.ShowSecurity(security);
        this.Transactions.NavigateRequested += this.Navigate;
        this.Transactions.RenamePayeeRequested += this.OnRenamePayeeInTransactions;
        this.Transactions.ViewSecurityRequested += security =>
        {
            this.ShowPane(this.SecuritiesPane);
            this.SecuritiesPane.Refresh();
            this.SecuritiesPane.Selected = security;
        };
        this.InitializeCharts();
        this.InitializeNavigation();
        this.Transactions.CategoriesChanged += () => this.Categories.Refresh();
        this.Categories.EditRequested += this.OnEditCategory;
        this.Categories.Message += this.ShowMessage;
        this.Categories.CategoriesChanged += () => this.Transactions.Refresh();
        this.Payees.RenameRequested += this.OnRenamePayee;
        this.SecuritiesPane.Message += this.ShowMessage;
        this.CurrenciesPane.Message += this.ShowMessage;
        this.AliasesPane.Message += this.ShowMessage;
        this.SecuritiesPane.ShowTransactions += this.ShowSecurity;
        this.LoansPane.Message += this.ShowMessage;
        this.LoansPane.ShowTransaction += this.ShowTransaction;
        this.LoansPane.AccountChanged += _ => this.Accounts.Refresh();
        this.Rentals.Selected += this.OnRentalSelected;
        this.RentSummaryPane.ShowPayments += (building, year) =>
        {
            this.ShowPane(this.RentPaymentsPane, fromSidebar: true);
            this.RentPaymentsPane.Show(building, year, null);
        };
        this.RentPaymentsPane.ShowTransaction += this.ShowTransaction;
        this.DownloadPane.ShowAccount += account =>
        {
            this.AccountsSection.IsExpanded = true;
            this.ShowAccountTransactions(account);
        };
    }

    /// <summary>Whether the transactions pane is showing <paramref name="subject"/> (a category, payee or security).</summary>
    private bool IsShowing(object subject) => this.Transactions.IsVisible && this.Transactions.Subject == subject;

    /// <summary>Shows a loan account's payments (as WPF does), any other account's transactions.</summary>
    private void ShowAccount(Account account)
    {
        if (account.Type == AccountType.Loan)
        {
            this.ShowPane(this.LoansPane, fromSidebar: true);
            this.LoansPane.ShowAccount(account);
            this.RecordView();
        }
        else
        {
            this.ShowTransactions().ShowAccount(account);
        }
    }

    /// <summary>Shows <paramref name="transaction"/> in its account (from a loan or rental payment).</summary>
    private void ShowTransaction(Transaction transaction)
    {
        if (transaction.Account != null)
        {
            this.AccountsSection.IsExpanded = true;
            this.ShowTransactions().ShowAccount(transaction.Account, transaction);
        }
    }

    /// <summary>A building or a year shows its summary; a year's department, its payments.</summary>
    private void OnRentalSelected(object item)
    {
        switch (item)
        {
            case RentBuilding building:
                this.ShowPane(this.RentSummaryPane, fromSidebar: true);
                this.RentSummaryPane.ShowBuilding(building);
                break;
            case RentalBuildingSingleYear year:
                this.ShowPane(this.RentSummaryPane, fromSidebar: true);
                this.RentSummaryPane.ShowYear(year);
                break;
            case RentalBuildingSingleYearSingleDepartment department:
                this.ShowPane(this.RentPaymentsPane, fromSidebar: true);
                this.RentPaymentsPane.ShowDepartment(department);
                break;
        }
    }

    /// <summary>Whether the open file's settings turn rental management on.</summary>
    private bool RentalManagement
    {
        get
        {
            try
            {
                return this.database != null && DatabaseSettings.LoadFrom(this.database).RentalManagement;
            }
            catch (Exception)
            {
                return false; // an unreadable settings file means the default: off
            }
        }
    }

    /// <summary>Shows or hides the RENTALS section, opening the accounts if it was the open one.</summary>
    private void ShowRentals(bool show)
    {
        this.MenuViewRentals.IsChecked = show;
        if (!show && this.RentalsSection.IsExpanded)
        {
            this.AccountsSection.IsExpanded = true;
        }
        this.RentalsSection.IsVisible = show;
    }

    /// <summary>View > Rental Management: turns the RENTALS section on or off, in the file's settings as WPF does.</summary>
    private async void OnViewRentalsClick(object? sender, RoutedEventArgs e)
    {
        if (this.database == null)
        {
            return;
        }
        bool show = !this.RentalsSection.IsVisible;
        try
        {
            DatabaseSettings settings = DatabaseSettings.LoadFrom(this.database);
            settings.RentalManagement = show;
            settings.Save();
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(new MessageRequest(ex.Message, "Error saving updated database settings", ex.ToString(), MessageBoxButton.OK, MessageBoxImage.Error));
        }
        this.ShowRentals(show);
        if (show)
        {
            this.RentalsSection.IsExpanded = true;
        }
    }

    /// <summary>Shows the transactions of <paramref name="security"/> (from a link in a report).</summary>
    private void ShowSecurity(Security security)
    {
        this.SecuritiesSection.IsExpanded = true;
        this.ShowTransactions().ShowSecurity(security);
    }

    /// <summary>The views that take the content area, one at a time.</summary>
    private Control[] Panes =>
        [this.Transactions, this.ReportPane, this.SecuritiesPane, this.CurrenciesPane, this.AliasesPane, this.LoansPane, this.RentSummaryPane, this.RentPaymentsPane, this.DownloadPane];

    /// <summary>
    /// Shows <paramref name="pane"/> in the content area, committing any edit in the one it replaces.
    /// <paramref name="fromSidebar"/>: the pane shows what is picked in the sidebar, which stays selected.
    /// </summary>
    private void ShowPane(Control pane, bool fromSidebar = false)
    {
        this.CommitAll();
        foreach (Control other in this.Panes)
        {
            other.IsVisible = other == pane;
        }
        this.SetChartsDirty();
        if (pane != this.Transactions && pane != this.LoansPane)
        {
            this.RecordView(); // loans are recorded once their account is shown
        }
        if (pane != this.Transactions && !fromSidebar)
        {
            // nothing stays selected in the sidebar, so picking any item returns to the transactions
            foreach (SelectingItemsControl list in this.Sidebar.GetVisualDescendants().OfType<SelectingItemsControl>())
            {
                list.SelectedItem = null;
            }
            foreach (TreeView tree in this.Sidebar.GetVisualDescendants().OfType<TreeView>())
            {
                tree.SelectedItem = null;
            }
        }
    }

    /// <summary>Commits the cell being edited in any view.</summary>
    private void CommitAll()
    {
        this.Transactions.CommitEdit();
        this.SecuritiesPane.CommitEdit();
        this.CurrenciesPane.CommitEdit();
        this.AliasesPane.CommitEdit();
        this.LoansPane.CommitEdit();
    }

    /// <summary>Puts the transactions back in the content area.</summary>
    private Views.TransactionsView ShowTransactions()
    {
        if (!this.Transactions.IsVisible)
        {
            this.ShowPane(this.Transactions);
        }
        return this.Transactions;
    }

    /// <summary>Shows <paramref name="report"/> in place of the transactions.</summary>
    /// <summary>Where reports keep their options: Reports next to the database, as in WPF.</summary>
    private string? ReportsFolder
    {
        get
        {
            string? path = this.database?.DatabasePath;
            return string.IsNullOrEmpty(path) ? null : Path.Combine(Path.GetDirectoryName(path)!, "Reports");
        }
    }

    public Task ShowReportAsync(Reports.Report report)
    {
        this.ShowPane(this.ReportPane);
        report.Navigate += this.OnReportNavigate;
        if (report.StateFolder == null)
        {
            report.LoadState(this.ReportsFolder);
        }
        return this.ReportPane.ShowAsync(report);
    }

    /// <summary>Shows a category's properties (or a new one's), then lists the categories again.</summary>
    private async void OnEditCategory(Category? category)
    {
        if (this.money == null)
        {
            return;
        }
        Category? saved = await Dialogs.CategoryDialog.EditAsync(this.money, category);
        if (saved != null)
        {
            this.Categories.Refresh();
            this.Categories.SelectedCategory = saved;
        }
    }

    /// <summary>
    /// Shows an account, category, payee or security from the transactions menu, selecting it in the sidebar too,
    /// and selects <paramref name="select"/> in it.
    /// </summary>
    private void Navigate(object target, Transaction? select)
    {
        switch (target)
        {
            case Account account:
                this.AccountsSection.IsExpanded = true;
                if (account.IsClosed && this.Accounts.ShowClosed == false)
                {
                    this.Accounts.ShowClosed = true;
                }
                this.Accounts.SelectedAccount = account;
                this.ShowTransactions().ShowAccount(account, select);
                break;
            case Category category:
                this.CategoriesSection.IsExpanded = true;
                this.Categories.SelectedCategory = category;
                this.ShowTransactions().ShowCategory(category, select);
                break;
            case Payee payee:
                this.PayeesSection.IsExpanded = true;
                this.Payees.SelectedPayee = payee;
                this.ShowTransactions().ShowPayee(payee, select);
                break;
            case Security security:
                this.SecuritiesSection.IsExpanded = true;
                this.SecuritiesList.SelectedSecurity = security;
                this.ShowTransactions().ShowSecurity(security, select);
                break;
        }
    }

    /// <summary>Rename Payee from the transactions menu: the view stays as it is, showing the new name.</summary>
    private async void OnRenamePayeeInTransactions(Payee payee)
    {
        if (this.money == null)
        {
            return;
        }
        this.CommitAll();
        if (await Dialogs.RenamePayeeDialog.RenameAsync(this.money, payee) != null)
        {
            this.Payees.Refresh();
            this.Transactions.Refresh();
        }
    }

    /// <summary>Renames a payee (and, optionally, keeps the rename as an alias), then shows the payee it became.</summary>
    private async void OnRenamePayee(Payee payee)
    {
        if (this.money == null)
        {
            return;
        }
        this.CommitAll();
        Payee? renamed = await Dialogs.RenamePayeeDialog.RenameAsync(this.money, payee);
        if (renamed != null)
        {
            this.Payees.Refresh();
            this.Payees.SelectedPayee = renamed; // raises Selected, which shows its transactions
            this.ShowTransactions().ShowPayee(renamed);
        }
    }

    private async void OnReportNetWorthClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null && this.Transactions.QuoteCache != null)
        {
            await this.ShowReportAsync(new Reports.NetWorthReport(this.money, this.Transactions.QuoteCache));
        }
    }

    private void OnViewCurrenciesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            this.ShowPane(this.CurrenciesPane);
            this.CurrenciesPane.Refresh();
        }
    }

    private void OnViewAliasesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            this.ShowPane(this.AliasesPane);
            this.AliasesPane.Refresh();
        }
    }

    /// <summary>The month the file's fiscal year starts (0 = January), from the settings file the WPF app keeps next to it.</summary>
    private int FiscalYearStart
    {
        get
        {
            try
            {
                return this.database == null ? 0 : DatabaseSettings.LoadFrom(this.database).FiscalYearStart;
            }
            catch (Exception)
            {
                return 0; // an unreadable settings file means the calendar year, as for a file without one
            }
        }
    }

    private async void OnTaxReportClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            await this.ShowReportAsync(new Reports.TaxReport(this.money, this.FiscalYearStart));
        }
    }

    private async void OnW2ReportClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            await this.ShowReportAsync(new Reports.W2Report(this.money, this.FiscalYearStart));
        }
    }

    private async void OnReportCashFlowClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            await this.ShowReportAsync(new Reports.CashFlowReport(this.money, this.FiscalYearStart));
        }
    }

    /// <summary>The retirement plan, whose options are kept in the same Reports/RetirementPlanState.xml next to the database as WPF.</summary>
    private async void OnReportRetirementPlanClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            string? folder = this.ReportsFolder;
            await this.ShowReportAsync(new Reports.RetirementPlanReport(this.money, this.Transactions.QuoteCache, Reports.RetirementPlanState.Load(folder)) { StateFolder = folder });
        }
    }

    private async void OnReportCashFlowForecastClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null && this.Transactions.QuoteCache != null)
        {
            await this.ShowReportAsync(new Reports.CashFlowForecastReport(this.money, this.Transactions.QuoteCache));
        }
    }

    private async void OnReportUnacceptedClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            await this.ShowReportAsync(new Reports.UnacceptedReport(this.money));
        }
    }

    private async void OnReportFutureBillsClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            await this.ShowReportAsync(new Reports.FutureBillsReport(this.money));
        }
    }

    private async void OnReportAccountSummaryClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            await this.ShowReportAsync(new Reports.AccountSummaryReport(this.money, this.Transactions.QuoteCache));
        }
    }

    private void OnViewSecuritiesClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null)
        {
            this.ShowPane(this.SecuritiesPane);
            this.SecuritiesPane.Refresh();
        }
    }

    /// <summary>Shows what a report links to.</summary>
    private void OnReportNavigate(object? sender, object target)
    {
        switch (target)
        {
            case Account account:
                this.AccountsSection.IsExpanded = true;
                this.ShowAccount(account);
                break;
            case Transaction transaction when transaction.Account != null:
                this.AccountsSection.IsExpanded = true;
                this.ShowTransactions().ShowAccount(transaction.Account, transaction);
                break;
            case Category category:
                this.ShowTransactions().ShowCategory(category);
                break;
            case Payee payee:
                this.ShowTransactions().ShowPayee(payee);
                break;
            case Security security:
                this.ShowSecurity(security);
                break;
            case Reports.TransactionList list:
                this.ShowTransactions().ShowList(list.Caption, list.Transactions);
                break;
        }
    }

    private async void OnReportInvestmentClick(object? sender, RoutedEventArgs e)
    {
        if (this.money != null && this.Transactions.QuoteCache != null)
        {
            Reports.PortfolioReport report = new Reports.PortfolioReport(this.money, this.Transactions.QuoteCache);
            report.SecuritySelected += (_, security) => this.ShowSecurity(security);
            await this.ShowReportAsync(report);
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => this.Close();

    // ---------------------------------------------------------------- saving

    /// <summary>Marks the file modified for changes that are saved (not balances or other computed values).</summary>
    private void OnMoneyChanged(object? sender, ChangeEventArgs e)
    {
        for (ChangeEventArgs? args = e; args != null; args = args.Next)
        {
            // the display currency comes from the file's settings, not its data: choosing it is no edit
            if (args.Item is not MoneyData && !(args.Item is Currencies && args.Name == "DefaultCurrency") &&
                args.ChangeType is ChangeType.Changed or ChangeType.Inserted or ChangeType.Deleted)
            {
                UiDispatcher.BeginInvoke(new Action(() =>
                {
                    this.SetDirty(true);
                    this.SetChartsDirty();
                }));
                return;
            }
        }
    }

    private void SetDirty(bool value)
    {
        this.dirty = value;
        this.Title = this.database == null ? "MyMoney"
            : $"{Path.GetFileName(this.database.DatabasePath)}{(value ? " — Edited" : "")} — MyMoney";
        this.SaveButton.IsEnabled = value;
        this.MenuSave.IsEnabled = value;
    }

    // ---------------------------------------------------------------- importing

    /// <summary>File > Import: picks QIF, OFX/QFX, CSV or MyMoney XML files and imports them.</summary>
    private async void OnImportClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null)
        {
            return;
        }
        IReadOnlyList<IStorageFile> files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Bank downloads and exports") { Patterns = ["*.ofx", "*.qfx", "*.qif", "*.csv", "*.xml", "*.mmdb"] },
                new FilePickerFileType("OFX files") { Patterns = ["*.ofx", "*.qfx"] },
                new FilePickerFileType("QIF files") { Patterns = ["*.qif"] },
                new FilePickerFileType("CSV files") { Patterns = ["*.csv"] },
                new FilePickerFileType("MyMoney databases (merge)") { Patterns = ["*.mmdb", "*.db"] },
                new FilePickerFileType("MyMoney XML files") { Patterns = ["*.xml"] },
                FilePickerFileTypes.All,
            ],
        });
        List<string> paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0)
        {
            await this.ImportFilesAsync(paths);
        }
    }

    /// <summary>
    /// Imports <paramref name="paths"/> into the open file (see <see cref="Importing.FileImport"/>). Afterwards it shows
    /// what happened in the download pane when there were OFX files or errors (as WPF shows its download tab),
    /// otherwise the account imported into.
    /// </summary>
    public async Task<Importing.FileImport?> ImportFilesAsync(IReadOnlyList<string> paths, Func<MoneyData, Account?, string?, Task<Account?>>? pickAccount = null)
    {
        if (this.money == null)
        {
            return null;
        }
        this.CommitAll();
        this.ShowMessage("Importing…");
        Importing.FileImport import = new Importing.FileImport(this.money, pickAccount, this.DatabaseFolder, this.Transactions.QuoteCache)
        {
            AttachmentFolder = this.database != null ? AttachmentFolder(this.database.DatabasePath) : null,
        };
        await import.ImportAsync(paths);

        this.Accounts.Refresh();
        this.Payees.Refresh();
        this.Categories.Refresh();
        this.SecuritiesList.Refresh();
        bool showResults = paths.Any(p => Path.GetExtension(p).ToLowerInvariant() is ".ofx" or ".qfx" or ".csv" or ".mmdb" or ".db")
            || import.Results.Any(r => r.IsError || r.Error != null);
        if (showResults)
        {
            this.ShowPane(this.DownloadPane);
            this.DownloadPane.Show(import.Results);
        }
        else if (import.LastAccount != null)
        {
            this.AccountsSection.IsExpanded = true;
            this.ShowAccountTransactions(import.LastAccount);
        }
        this.ShowMessage(import.TransactionCount > 0 ? $"Loaded {import.TransactionCount} transactions" : "No new transactions");
        return import;
    }

    /// <summary>The folder of the open database (where WPF keeps CsvMaps, Reports, Logs…), or null.</summary>
    private string? DatabaseFolder => this.database != null ? Path.GetDirectoryName(this.database.DatabasePath) : null;

    /// <summary>The account list's Import CSV…: picks a CSV file and imports it into <paramref name="account"/>.</summary>
    private async Task PickAndImportCsvAsync(Account account)
    {
        IReadOnlyList<IStorageFile> files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import .csv file",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("CSV files") { Patterns = ["*.csv"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is string path)
        {
            await this.ImportCsvIntoAsync(account, path);
        }
    }

    /// <summary>Imports the CSV file <paramref name="path"/> into <paramref name="account"/> and shows the results.</summary>
    public async Task<Importing.FileImport?> ImportCsvIntoAsync(Account account, string path)
    {
        if (this.money == null)
        {
            return null;
        }
        this.CommitAll();
        Importing.FileImport import = new Importing.FileImport(this.money, null, this.DatabaseFolder, this.Transactions.QuoteCache);
        await import.ImportCsvIntoAsync(account, path);
        this.Accounts.Refresh();
        this.Payees.Refresh();
        this.SecuritiesList.Refresh();
        if (import.Results.Count > 0)
        {
            this.ShowPane(this.DownloadPane);
            this.DownloadPane.Show(import.Results);
        }
        this.ShowMessage(import.TransactionCount > 0 ? $"Loaded {import.TransactionCount} transactions" : "No new transactions");
        return import;
    }

    /// <summary>Selects <paramref name="account"/> in the sidebar and shows it.</summary>
    private void ShowAccountTransactions(Account account)
    {
        if (account.IsClosed && this.Accounts.ShowClosed == false)
        {
            this.Accounts.ShowClosed = true;
        }
        if (this.Accounts.SelectedAccount == account)
        {
            this.ShowAccount(account);
        }
        else
        {
            this.Accounts.SelectedAccount = account; // raises Selected, which shows it
        }
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e) => await this.SaveAsync();

    /// <summary>Writes all changes to the open file. Returns false if saving failed.</summary>
    private async Task<bool> SaveAsync()
    {
        if (this.money == null || this.database == null || !this.dirty)
        {
            return true;
        }
        this.CommitAll();
        try
        {
            Stopwatch watch = Stopwatch.StartNew();
            this.money.Save(this.database);
            this.SetDirty(false);
            if (AppSettings.Current?.PlaySounds == true)
            {
                Sounds.Play(Sounds.Ding); // as WPF does
            }
            this.ShowMessage($"Saved to {Path.GetFileName(this.database.DatabasePath)} in {watch.ElapsedMilliseconds} ms");
            return true;
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(new MessageRequest(ex.Message, "Error saving data", ex.ToString(), MessageBoxButton.OK, MessageBoxImage.Error));
            return false;
        }
    }

    /// <summary>If there are unsaved changes, asks whether to save them. Returns false if the user cancels.</summary>
    private async Task<bool> ConfirmDiscardOrSaveAsync()
    {
        this.CommitAll();
        if (!this.dirty)
        {
            return true;
        }
        MessageBoxResult answer = await MessageDialog.ShowAsync(new MessageRequest(
            "Do you want to save your changes?", "Save Changes", null, MessageBoxButton.YesNoCancel, MessageBoxImage.Question));
        return answer switch
        {
            MessageBoxResult.Yes => await this.SaveAsync(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    /// <summary>Holds the window open until unsaved changes are saved or discarded.</summary>
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (this.closeConfirmed || !this.dirty)
        {
            return;
        }
        e.Cancel = true;
        if (await this.ConfirmDiscardOrSaveAsync())
        {
            this.closeConfirmed = true;
            this.Close();
        }
    }

    // ---------------------------------------------------------------- status

    /// <inheritdoc />
    public void ShowMessage(string text) => UiDispatcher.BeginInvoke(new Action(() => this.StatusText.Text = text));

    /// <inheritdoc />
    public void ShowOutput(string text) => this.ShowMessage(text);

    /// <inheritdoc />
    public void ShowProgress(int min, int max, int value) { }

    /// <inheritdoc />
    public void ShowProgress(string message, int min, int max, int value) => this.ShowMessage(message);
}
