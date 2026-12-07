using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.NUnit;
using MyMoney.App.Views;
using Walkabout.Data;

namespace MyMoney.App.Tests;

[Explicit]
public class RealFileSmoke
{
    [AvaloniaTest]
    public void PortfolioOfEveryInvestmentAccount()
    {
        string path = Environment.GetEnvironmentVariable("REAL_FILE")!;
        MainWindowDriver app = new MainWindowDriver(path);
        int ok = 0, failed = 0;
        foreach (Account a in app.Accounts.Items.OfType<Account>().Where(a => a.IsInvestmentAccount).ToList())
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            app.SelectAccount(a.Name);
            app.Get<TabStrip>("AccountTabs").SelectedIndex = 1;
            ReportView view = app.Get<ReportView>("PortfolioView");
            MainWindowDriver.WaitUntil(() => view.Writer != null && view.Generating.IsCompleted && (view.Report as MyMoney.App.Reports.PortfolioReport)?.Account == a, 60000);
            string error = app.Get<Avalonia.Controls.TextBlock>("ErrorText").Text ?? "";
            if (error.Length > 0) { failed++; TestContext.Out.WriteLine($"account #{ok + failed}: {error}"); } else { ok++; }
            TestContext.Out.WriteLine($"account #{ok + failed}: {watch.ElapsedMilliseconds} ms, {view.Writer?.Lines.Count} lines");
        }
        TestContext.Out.WriteLine($"ok={ok} failed={failed}");
    }

    [AvaloniaTest]
    public void EveryReport()
    {
        MainWindowDriver app = new MainWindowDriver(Environment.GetEnvironmentVariable("REAL_FILE")!);
        ReportView pane = app.Get<ReportView>("ReportPane");
        foreach (string item in ReportsMenuTests.Items)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            app.ClickMenu(item);
            MainWindowDriver.WaitUntil(() => pane.Writer != null && pane.Generating.IsCompleted, 120000);
            MainWindowDriver.Settle();
            TestContext.Out.WriteLine($"{item}: {watch.ElapsedMilliseconds} ms, {pane.Writer?.Lines.Count} lines, error='{app.Get<Avalonia.Controls.TextBlock>("ErrorText").Text}'");
        }
    }

    /// <summary>Every loan account in the loans view, every rental building's summary and payments; counts and timings only.</summary>
    [AvaloniaTest]
    public void LoansAndRentals()
    {
        MainWindowDriver app = new MainWindowDriver(Environment.GetEnvironmentVariable("REAL_FILE")!);
        LoansView loans = app.Get<LoansView>("LoansPane");
        foreach (Account a in app.Accounts.Items.OfType<Account>().Where(a => a.Type == AccountType.Loan).ToList())
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                app.SelectAccount(a.Name);
                TestContext.Out.WriteLine($"loan: {watch.ElapsedMilliseconds} ms, {loans.Payments.Count} payments, visible={loans.IsVisible}");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"loan failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        MyMoney.App.Selectors.RentalsSelector rentals = app.Window.FindControl<MyMoney.App.Selectors.RentalsSelector>("Rentals")!; // its section is hidden unless rental management is on
        RentSummaryView summary = app.Window.FindControl<RentSummaryView>("RentSummaryPane")!;
        RentPaymentsView payments = app.Window.FindControl<RentPaymentsView>("RentPaymentsPane")!;
        var w = System.Diagnostics.Stopwatch.StartNew();
        rentals.Refresh();
        TestContext.Out.WriteLine($"rentals: {rentals.Buildings.Count} buildings in {w.ElapsedMilliseconds} ms");
        foreach (RentBuilding b in rentals.Buildings)
        {
            try
            {
                summary.ShowBuilding(b);
                payments.Show(b, null, null);
                TestContext.Out.WriteLine($"building: {b.Years.Count} years, {payments.Payments.Count} payments");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"building failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// On a COPY of the real file: account properties (OK with no change), a new account, deleting the account with the
    /// most transactions, then saving and reopening. Counts, timings and errors only.
    /// </summary>
    [AvaloniaTest]
    public void AccountEditsAndSave()
    {
        string path = Environment.GetEnvironmentVariable("REAL_FILE")!;
        Assert.That(path, Does.Contain("scratchpad"), "only ever on a copy");
        MainWindowDriver app = new MainWindowDriver(path);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int before = app.Money.Accounts.Count;
        Avalonia.Controls.MenuItem Item(string header) => app.Accounts.ContextMenu!.Items.OfType<Avalonia.Controls.MenuItem>().Single(i => (string?)i.Header == header);
        void Click(string header)
        {
            Item(header).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
            MainWindowDriver.Settle();
        }

        app.SelectAccount(app.Accounts.Items.OfType<Account>().First(a => a.Type != AccountType.Loan).Name);
        MainWindowDriver.AnswerNextDialog("OK");
        Click("_Properties…");
        TestContext.Out.WriteLine($"properties OK: {watch.ElapsedMilliseconds} ms");

        watch.Restart();
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: d => d.FindControl<TextBox>("AccountNameBox")!.Text = "Smoke Test Account");
        Click("_New Account…");
        TestContext.Out.WriteLine($"new account: {watch.ElapsedMilliseconds} ms, added={app.Money.Accounts.FindAccount("Smoke Test Account") != null}");

        Account biggest = app.Accounts.Items.OfType<Account>().Where(a => a.Type != AccountType.Loan)
            .OrderByDescending(a => app.Money.Transactions.GetTransactionsFrom(a).Count).First();
        int count = app.Money.Transactions.GetTransactionsFrom(biggest).Count;
        app.SelectAccount(biggest.Name);
        watch.Restart();
        MainWindowDriver.AnswerNextDialog("Yes");
        Click("Delete _Account");
        TestContext.Out.WriteLine($"delete (account with {count} transactions): {watch.ElapsedMilliseconds} ms, deleted={biggest.IsDeleted}");

        watch.Restart();
        app.Click("SaveButton");
        MainWindowDriver.WaitUntil(() => !app.Get<Avalonia.Controls.Button>("SaveButton").IsEnabled || MyMoney.App.Dialogs.Modal.OpenDialogs.Count > 0, 120000);
        TestContext.Out.WriteLine($"save: {watch.ElapsedMilliseconds} ms, error dialogs={MyMoney.App.Dialogs.Modal.OpenDialogs.Count}");

        MainWindowDriver reopened = new MainWindowDriver(path);
        TestContext.Out.WriteLine($"accounts before={before} after reopen={reopened.Money.Accounts.Count}, smoke account saved={reopened.Money.Accounts.FindAccount("Smoke Test Account") != null}");
        Assert.That(MyMoney.App.Dialogs.Modal.OpenDialogs, Is.Empty);
    }

    /// <summary>
    /// Merges a second COPY of the real file into a first: identical files, so nothing should change. Any change means
    /// the "same values" check misses something. Counts and timings only.
    /// </summary>
    [AvaloniaTest]
    public void MergeAnIdenticalCopy()
    {
        string path = Environment.GetEnvironmentVariable("REAL_FILE")!;
        string other = Environment.GetEnvironmentVariable("REAL_FILE_2")!;
        Assert.That(path + other, Does.Contain("scratchpad"), "only ever on copies");
        MainWindowDriver app = new MainWindowDriver(path);
        MainWindowDriver.Settle(1500);
        bool dirtyAfterOpen = app.Get<Avalonia.Controls.Button>("SaveButton").IsEnabled;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        MainWindowDriver.AnswerNextDialog("OK");
        Task<MyMoney.App.Importing.FileImport?> task = app.Window.ImportFilesAsync([other]);
        MainWindowDriver.WaitUntil(() => task.IsCompleted, 300000);
        var import = task.Result!;
        TestContext.Out.WriteLine($"merge: {watch.ElapsedMilliseconds} ms, accounts={import.Results.Count}, merged={import.TransactionCount}, errors={import.Results.Count(r => r.IsError)}, dirty after open={dirtyAfterOpen}");
        foreach (var r in import.Results.Where(r => r.Added.Count > 0).Take(5))
        {
            // which fields differ, never values
            var t = r.Added[0];
            TestContext.Out.WriteLine($"changed: split={t.IsSplit} investment={t.Investment != null} transfer={t.Transfer != null} status={t.Status}");
        }
    }

    /// <summary>
    /// On a COPY of the real file: balances the busiest bank account, cancels (nothing may change), and searches every
    /// account. Counts and timings only.
    /// </summary>
    [AvaloniaTest]
    public void BalanceCancelAndSearch()
    {
        string path = Environment.GetEnvironmentVariable("REAL_FILE")!;
        Assert.That(path, Does.Contain("scratchpad"), "only ever on a copy");
        MainWindowDriver app = new MainWindowDriver(path);
        Account busiest = app.Accounts.Items.OfType<Account>()
            .Where(a => a.Type is AccountType.Checking or AccountType.Savings or AccountType.Credit)
            .OrderByDescending(a => app.Money.Transactions.GetTransactionsFrom(a).Count).First();
        TestContext.Out.WriteLine($"after open: edited={app.Window.Title?.Contains("Edited")}");
        string? firstChange = null;
        app.Money.Changed += (_, e) =>
        {
            for (ChangeEventArgs? c = e; c != null && firstChange == null; c = c.Next)
            {
                if (c.ChangeType is ChangeType.Changed or ChangeType.Inserted or ChangeType.Deleted && c.Item is not Walkabout.Data.MyMoney)
                {
                    firstChange = $"{c.Item?.GetType().Name}.{c.Name} {c.ChangeType}";
                }
            }
        };
        Dictionary<Transaction, (TransactionStatus, DateTime?)> before = app.Money.Transactions.GetTransactionsFrom(busiest)
            .ToDictionary(t => t, t => (t.Status, t.ReconciledDate));
        app.SelectAccount(busiest.Name);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        app.Accounts.ContextMenu!.Items.OfType<Avalonia.Controls.MenuItem>().Single(i => (string?)i.Header == "_Balance account")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
        MainWindowDriver.Settle();
        TestContext.Out.WriteLine($"balance start: {watch.ElapsedMilliseconds} ms, account transactions={before.Count}, rows shown={app.Rows.Count}, " +
            $"done enabled={app.Get<Avalonia.Controls.Button>("BalanceDoneButton").IsEnabled}");

        watch.Restart();
        app.Click("BalanceCancelButton");
        int changed = before.Count(p => (p.Key.Status, p.Key.ReconciledDate) != p.Value || p.Key.IsReconciling);
        TestContext.Out.WriteLine($"cancel: {watch.ElapsedMilliseconds} ms, changed transactions={changed}, edited={app.Window.Title?.Contains("Edited")}, first change={firstChange}");
        Assert.That(changed, Is.EqualTo(0));

        watch.Restart();
        app.Get<MyMoney.App.Views.TransactionsView>("Transactions").QuickFilter = "*a";
        MainWindowDriver.Settle();
        TestContext.Out.WriteLine($"search every account: {watch.ElapsedMilliseconds} ms, rows={app.Rows.Count}");
        Assert.That(MyMoney.App.Dialogs.Modal.OpenDialogs, Is.Empty);
    }

    [AvaloniaTest]
    public void TrendGraphOfEveryAccount()
    {
        string path = Environment.GetEnvironmentVariable("REAL_FILE")!;
        Assert.That(path, Does.Contain("scratchpad"), "only ever on a copy");
        MainWindowDriver app = new MainWindowDriver(path);
        MyMoney.App.Charts.TrendGraph graph = app.Window.FindControl<MyMoney.App.Charts.TrendGraph>("TransactionGraph")!;
        foreach (Account a in app.Accounts.Items.OfType<Account>().ToList())
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            app.SelectAccount(a.Name);
            while (graph.Generator == null && watch.ElapsedMilliseconds < 60000)
            {
                MainWindowDriver.Settle(20);
            }
            TestContext.Out.WriteLine($"{a.Type}: {watch.ElapsedMilliseconds} ms, transactions={app.Rows.Count}, days={graph.SelectedSeries?.Values.Count ?? 0}, generator={graph.Generator?.GetType().Name}");
        }
        TestContext.Out.WriteLine($"edited={app.Window.Title?.Contains("Edited")}");
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));
    }

    [AvaloniaTest]
    public void ChartTabsOnTheBusiestAccountAndCategory()
    {
        string path = Environment.GetEnvironmentVariable("REAL_FILE")!;
        Assert.That(path, Does.Contain("scratchpad"), "only ever on a copy");
        MainWindowDriver app = new MainWindowDriver(path);
        Account busiest = app.Accounts.Items.OfType<Account>()
            .OrderByDescending(a => app.Money.Transactions.GetTransactionsFrom(a).Count).First();
        Category biggest = app.Money.Categories.GetRootCategories()
            .OrderByDescending(c => app.Money.Transactions.GetTransactionsByCategory(c, null).Count).First();
        Avalonia.Controls.TabControl tabs = app.Window.FindControl<Avalonia.Controls.TabControl>("ChartTabs")!;
        void Time(string what)
        {
            foreach (string tab in new[] { "TabTrends", "TabHistory", "TabIncomes", "TabExpenses" })
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                tabs.SelectedItem = app.Window.FindControl<Avalonia.Controls.TabItem>(tab);
                MainWindowDriver.Settle(20);
                TestContext.Out.WriteLine($"{what} {tab}: {watch.ElapsedMilliseconds} ms");
            }
        }
        app.SelectAccount(busiest.Name);
        TestContext.Out.WriteLine($"account rows={app.Rows.Count}, history columns={app.Window.FindControl<MyMoney.App.Charts.HistoryChart>("HistoryChart")!.Columns.Count}");
        Time("account");
        app.OpenSection("CATEGORIES");
        app.Get<Avalonia.Controls.TreeView>("CategoryTree").SelectedItem = biggest;
        MainWindowDriver.Settle();
        TestContext.Out.WriteLine($"category rows={app.Rows.Count}");
        Time("category");
        TestContext.Out.WriteLine($"slices={app.Window.FindControl<MyMoney.App.Charts.CategoryChart>("PieChartExpenses")!.Slices.Count}, edited={app.Window.Title?.Contains("Edited")}");
        Assert.That(app.Window.Title, Does.Not.Contain("Edited"));
    }
}
