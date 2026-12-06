using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Walkabout.Data;
using Walkabout.Utilities;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App;

/// <summary>Main window: open a .mmdb file, list its accounts, and show the selected account's transactions. Read-only for now.</summary>
public partial class MainWindow : Window, IStatusService
{
    private MoneyData? money;

    /// <summary>Creates the window, and opens <paramref name="fileToOpen"/> once shown when given.</summary>
    public MainWindow(string? fileToOpen)
    {
        this.InitializeComponent();
        if (fileToOpen != null)
        {
            this.Opened += async (_, _) => await this.OpenFileAsync(fileToOpen);
        }
    }

    /// <summary>Required by the XAML previewer.</summary>
    public MainWindow() : this(null) { }

    /// <summary>Lets the user pick a MyMoney database and opens it.</summary>
    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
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
            this.money = loaded;
            this.FileText.Text = path;
            this.AccountList.ItemsSource = loaded.Accounts.GetAccounts(false).OrderBy(a => a.Name).ToList();
            this.ShowMessage($"{loaded.Accounts.Count} accounts, {loaded.Transactions.Count} transactions");
        }
        catch (Exception ex)
        {
            this.ShowMessage($"Could not open {path}: {ex.Message}");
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

    /// <summary>Shows the selected account's transactions.</summary>
    private void OnAccountSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (this.money != null && this.AccountList.SelectedItem is Account account)
        {
            this.TransactionGrid.ItemsSource = this.money.Transactions.GetTransactionsFrom(account);
        }
    }

    /// <inheritdoc />
    public void ShowMessage(string text) => UiDispatcher.BeginInvoke(new Action(() => this.StatusText.Text = text));

    /// <inheritdoc />
    public void ShowOutput(string text) => this.ShowMessage(text);

    /// <inheritdoc />
    public void ShowProgress(int min, int max, int value) { }

    /// <inheritdoc />
    public void ShowProgress(string message, int min, int max, int value) => this.ShowMessage(message);
}
