using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>A small .mmdb file written by the core, in its own temporary folder.</summary>
public sealed class SampleFile : IDisposable
{
    private readonly string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MyMoneyAppTests", Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Creates Checking (salary 3,000.00 reconciled; groceries -120.50 cleared; transfer -500.00 to Credit Card),
    /// Credit Card (groceries -45.25), Brokerage (cash 5,000.00 in; buy 10 MSFT at 400.00), an empty Loan account (Mortgage) and an empty closed account (Old Savings),
    /// with categories Salary, Food:Groceries and Utilities:Power, and securities MSFT (Microsoft, an equity priced 450.00) and VTI (Total Market).
    /// <paramref name="addMore"/> adds a test's own data before the file is saved.
    /// </summary>
    public SampleFile(Action<MoneyData>? addMore = null)
    {
        Directory.CreateDirectory(this.folder);
        this.Path = System.IO.Path.Combine(this.folder, "sample.mmdb");

        MoneyData m = new MoneyData();
        Account checking = m.Accounts.AddAccount("Checking");
        checking.Type = AccountType.Checking;
        Account card = m.Accounts.AddAccount("Credit Card");
        card.Type = AccountType.Credit;
        Category groceries = m.Categories.GetOrCreateCategory("Food:Groceries", CategoryType.Expense);
        Category salary = m.Categories.GetOrCreateCategory("Salary", CategoryType.Income);
        m.Categories.GetOrCreateCategory("Utilities:Power", CategoryType.Expense);

        Transaction Add(Account a, string date, string? payee, Category? c, decimal amount, TransactionStatus s = TransactionStatus.None)
        {
            Transaction t = m.Transactions.NewTransaction(a);
            t.Date = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture);
            t.Payee = payee == null ? null : m.Payees.FindPayee(payee, true);
            t.Category = c;
            t.Amount = amount;
            t.Status = s;
            m.Transactions.AddTransaction(t);
            return t;
        }
        Add(checking, "2026-11-01", "Employer", salary, 3000m, TransactionStatus.Reconciled);
        Add(checking, "2026-11-03", "Market", groceries, -120.50m, TransactionStatus.Cleared);
        Add(card, "2026-11-05", "Market", groceries, -45.25m);
        m.Transfer(Add(checking, "2026-11-20", null, null, -500m), card);

        Account brokerage = m.Accounts.AddAccount("Brokerage");
        brokerage.Type = AccountType.Brokerage;
        Security msft = m.Securities.FindSymbol("MSFT", true);
        msft.Name = "Microsoft";
        msft.SecurityType = SecurityType.Equity;
        msft.Price = 450m;
        Security vti = m.Securities.FindSymbol("VTI", true);
        vti.Name = "Total Market";
        Add(brokerage, "2026-10-01", "Deposit", null, 5000m);
        Transaction buy = Add(brokerage, "2026-10-02", "Broker", null, -4000m);
        buy.InvestmentType = InvestmentType.Buy;
        buy.InvestmentSecurity = msft;
        buy.InvestmentUnits = 10m;
        buy.InvestmentUnitPrice = 400m;

        Account old = m.Accounts.AddAccount("Old Savings");
        old.Type = AccountType.Savings;
        old.IsClosed = true;

        Account loan = m.Accounts.AddAccount("Mortgage");
        loan.Type = AccountType.Loan;

        addMore?.Invoke(m);

        SqliteDatabase database = new SqliteDatabase { DatabasePath = this.Path };
        database.LazyCreateTables();
        m.Save(database);
    }

    /// <summary>Full path of the file.</summary>
    public string Path { get; }

    /// <summary>Loads the file from disk into a fresh, independent copy of the data.</summary>
    public MoneyData Reload()
    {
        SqliteDatabase database = new SqliteDatabase { DatabasePath = this.Path };
        database.Create();
        return database.Load(null);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            Directory.Delete(this.folder, recursive: true);
        }
        catch (IOException)
        {
            // SQLite may still hold the file briefly; the OS cleans temp folders
        }
    }
}
