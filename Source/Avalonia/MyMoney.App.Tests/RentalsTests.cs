using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MyMoney.App.Selectors;
using MyMoney.App.Views;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>Rental management: the buildings tree, the summary of a building or year, its payments, and the building dialog.</summary>
public class RentalsTests
{
    private SampleFile file = null!;

    /// <summary>
    /// Maple Street (owned 60% by Alice, 40% by Bob), its categories under Rental:, with from Checking:
    /// 2025: rent 1,200.00, taxes -800.00;
    /// 2026: rent 1,250.00 twice, repairs -300.25, a -1,000.00 split of mortgage interest -600.00, management -150.00 and
    /// groceries -250.00 (not the building's), garden maintenance -75.50 (a subcategory of Rental:Maintenance).
    /// Oak Avenue has only an income category (Oak:Rent): 900.00 in 2026.
    /// </summary>
    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        Account checking = m.Accounts.FindAccount("Checking");
        Category Cat(string name, CategoryType type = CategoryType.Expense) => m.Categories.GetOrCreateCategory(name, type);
        Category rent = Cat("Rental:Rent", CategoryType.Income);
        Category taxes = Cat("Rental:Taxes");
        Category repairs = Cat("Rental:Repairs");
        Category maintenance = Cat("Rental:Maintenance");
        Category garden = Cat("Rental:Maintenance:Garden");
        Category management = Cat("Rental:Management");
        Category interest = Cat("Rental:Mortgage Interest");
        Category oakRent = Cat("Oak:Rent", CategoryType.Income);

        Transaction Add(string date, decimal amount, Category? category)
        {
            Transaction t = m.Transactions.NewTransaction(checking);
            t.Date = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture);
            t.Payee = m.Payees.FindPayee("Tenant", true);
            t.Category = category;
            t.Amount = amount;
            m.Transactions.AddTransaction(t);
            return t;
        }
        Add("2025-06-01", 1200m, rent);
        Add("2025-12-01", -800m, taxes);
        Add("2026-01-01", 1250m, rent);
        Add("2026-02-01", 1250m, rent);
        Add("2026-02-15", -300.25m, repairs);
        Transaction split = Add("2026-03-01", -1000m, null);
        foreach ((Category c, decimal amount) in new[] { (interest, -600m), (management, -150m), (m.Categories.FindCategory("Food:Groceries"), -250m) })
        {
            Split s = split.NonNullSplits.NewSplit();
            s.Category = c;
            s.Amount = amount;
            split.Splits.AddSplit(s);
        }
        split.Category = m.Categories.Split;
        Add("2026-03-05", -75.50m, garden);
        Add("2026-04-01", 900m, oakRent);

        m.Buildings.Add(new RentBuilding(m.Buildings)
        {
            Name = "Maple Street",
            OwnershipName1 = "Alice",
            OwnershipPercentage1 = 60,
            OwnershipName2 = "Bob",
            OwnershipPercentage2 = 40,
            CategoryForIncome = rent.Id,
            CategoryForTaxes = taxes.Id,
            CategoryForRepairs = repairs.Id,
            CategoryForMaintenance = maintenance.Id,
            CategoryForManagement = management.Id,
            CategoryForInterest = interest.Id,
        });
        // only an income category: the core's own aggregation fails on such a building
        m.Buildings.Add(new RentBuilding(m.Buildings)
        {
            Name = "Oak Avenue",
            CategoryForIncome = oakRent.Id,
            CategoryForTaxes = -1,
            CategoryForRepairs = -1,
            CategoryForMaintenance = -1,
            CategoryForManagement = -1,
            CategoryForInterest = -1,
        });
    });

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    /// <summary>The selector, summary and payments views side by side, wired as the main window would.</summary>
    private sealed record Shown(MoneyData Money, SqliteDatabase Database, Window Window, RentalsSelector Selector, RentSummaryView Summary, RentPaymentsView Payments);

    private Shown ShowRentals()
    {
        (MoneyData money, SqliteDatabase database) = HostedView.Open(this.file);
        RentalsSelector selector = new RentalsSelector { Money = money };
        RentSummaryView summary = new RentSummaryView();
        RentPaymentsView payments = new RentPaymentsView { Money = money, IsVisible = false };
        selector.Selected += item =>
        {
            summary.IsVisible = item is not RentalBuildingSingleYearSingleDepartment;
            payments.IsVisible = !summary.IsVisible;
            switch (item)
            {
                case RentBuilding b:
                    summary.ShowBuilding(b);
                    break;
                case RentalBuildingSingleYear y:
                    summary.ShowYear(y);
                    break;
                case RentalBuildingSingleYearSingleDepartment d:
                    payments.ShowDepartment(d);
                    break;
            }
        };
        summary.ShowPayments += (building, year) =>
        {
            summary.IsVisible = false;
            payments.IsVisible = true;
            payments.Show(building, year, null);
        };
        Grid grid = new Grid { ColumnDefinitions = new ColumnDefinitions("300,*") };
        grid.Children.Add(selector);
        Panel content = new Panel { [Grid.ColumnProperty] = 1 };
        content.Children.Add(summary);
        content.Children.Add(payments);
        grid.Children.Add(content);
        Window window = HostedView.Show(grid);
        return new Shown(money, database, window, selector, summary, payments);
    }

    private static void Pick(Shown s, object item)
    {
        s.Selector.SelectedItem = item;
        MainWindowDriver.Settle();
    }

    private static RentBuilding Maple(Shown s) => s.Selector.Buildings.Single(b => b.Name == "Maple Street");

    [AvaloniaTest]
    public void TreeListsBuildingsYearsAndDepartmentsWithTheirTotals()
    {
        Shown s = this.ShowRentals();
        Assert.That(s.Selector.Buildings.Select(b => b.Name), Is.EqualTo(new[] { "Maple Street", "Oak Avenue" }));
        RentBuilding maple = Maple(s);
        Assert.That(maple.Years.Keys, Is.EqualTo(new[] { 2026, 2025 }), "newest year first");
        RentalBuildingSingleYear y2026 = maple.Years[2026];
        Assert.That(y2026.Departments.Select(d => (d.Name, d.Total)), Is.EqualTo(new[]
        {
            ("Income", 2500m), ("Taxes", 0m), ("Repairs", -300.25m), ("Maintenance", -75.50m), ("Management", -150m), ("Interest", -600m),
        }));
        // 2,500.00 - 300.25 - 75.50 - 150.00 - 600.00
        Assert.That((y2026.TotalIncome, y2026.TotalExpense, y2026.TotalProfit), Is.EqualTo((2500m, -1125.75m, 1374.25m)));
        Assert.That((maple.Years[2025].TotalIncome, maple.Years[2025].TotalExpense), Is.EqualTo((1200m, -800m)));
        Assert.That(maple.TotalProfit, Is.EqualTo(1774.25m));
        RentBuilding oak = s.Selector.Buildings.Single(b => b.Name == "Oak Avenue");
        Assert.That(oak.Years[2026].Departments.Select(d => d.Total), Is.EqualTo(new[] { 900m, 0m, 0m, 0m, 0m, 0m }));
    }

    [AvaloniaTest]
    public void SummaryOfAYearAndOfAllYears()
    {
        Shown s = this.ShowRentals();
        Pick(s, Maple(s).Years[2026]);
        RentSummaryView v = s.Summary;
        Assert.That((v.Period, v.TotalIncomes, v.TotalExpensesTaxes, v.TotalExpensesRepairs, v.TotalExpensesMaintenance, v.TotalExpensesManagement, v.TotalExpensesInterest),
            Is.EqualTo(("2026", 2500m, 0m, -300.25m, -75.50m, -150m, -600m)));
        // profit 1,374.25: 60% = 824.55, 40% = 549.70
        Assert.That((v.TotalExpenses, v.TotalProfit, v.TotalProfitOwner1, v.TotalProfitOwner2), Is.EqualTo((-1125.75m, 1374.25m, 824.55m, 549.70m)));
        Assert.That(HostedView.Find<TextBlock>(v, "RentOwner1Text").Text, Is.EqualTo("Alice 60%"));
        Assert.That(HostedView.Find<TextBlock>(v, "RentProfitText").Text, Is.EqualTo(1374.25m.ToString("C")));

        Pick(s, Maple(s));
        // income 3,700.00; expenses -800.00 - 300.25 - 75.50 - 150.00 - 600.00 = -1,925.75
        Assert.That((v.Period, v.TotalIncomes, v.TotalExpenses, v.TotalProfit, v.TotalProfitOwner1, v.TotalProfitOwner2),
            Is.EqualTo(("2025 - 2026", 3700m, -1925.75m, 1774.25m, 1064.55m, 709.70m)));
        Assert.That(HostedView.Find<TextBlock>(v, "RentBuildingText").Text, Is.EqualTo("Maple Street"));

        Pick(s, s.Selector.Buildings.Single(b => b.Name == "Oak Avenue"));
        Assert.That(HostedView.Find<TextBlock>(v, "RentOwner1Text").IsVisible, Is.False, "no owners set");
    }

    [AvaloniaTest]
    public void PaymentsOfADepartmentAndOfAYearAddUpToTheirTotals()
    {
        Shown s = this.ShowRentals();
        Pick(s, Maple(s).Years[2026].Departments.Single(d => d.Name == "Interest"));
        Assert.That(s.Payments.IsVisible, Is.True);
        Assert.That(s.Payments.Payments.Select(p => (p.Date, p.CategoryName, p.Amount)),
            Is.EqualTo(new[] { (new DateTime(2026, 3, 1), "Rental:Mortgage Interest", -600m) }), "only the building's part of the split");

        Pick(s, Maple(s).Years[2026]);
        HostedView.Click(s.Summary, "RentPaymentsButton");
        Assert.That(s.Payments.IsVisible, Is.True);
        Assert.That(s.Payments.Payments.Select(p => (p.Department, p.Amount)), Is.EqualTo(new[]
        {
            ("Income", 1250m), ("Income", 1250m), ("Repairs", -300.25m), ("Management", -150m), ("Interest", -600m), ("Maintenance", -75.50m),
        }));
        Assert.That(s.Payments.Total, Is.EqualTo(1374.25m), "the year's profit");
        // grouped by month, each group with its total
        Assert.That(s.Payments.Payments.Select(p => p.Group).Distinct(), Is.EqualTo(new[]
        {
            $"{new DateTime(2026, 1, 1):yyyy-MM MMMM}   {1250m:C}", $"{new DateTime(2026, 2, 1):yyyy-MM MMMM}   {949.75m:C}", $"{new DateTime(2026, 3, 1):yyyy-MM MMMM}   {-825.50m:C}",
        }));
        Assert.That(HostedView.Find<TextBlock>(s.Payments, "RentPaymentsTotalText").Text, Does.StartWith("6 payments"));

        Transaction? shown = null;
        s.Payments.ShowTransaction += t => shown = t;
        s.Payments.SelectedPayment = s.Payments.Payments[4];
        MainWindowDriver.Settle();
        HostedView.Click(s.Payments, "RentTransactionButton");
        Assert.That(shown?.Amount, Is.EqualTo(-1000m), "the whole split transaction");
    }

    [AvaloniaTest]
    public void NewBuildingIsSaved()
    {
        Shown s = this.ShowRentals();
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            Assert.That(HostedView.Field<TextBox>(dialog, "RentalNameBox").Text, Is.EqualTo("New Rental"));
            Assert.That(HostedView.Field<AutoCompleteBox>(dialog, "RentalTaxesBox").Text, Is.Empty, "no category yet");
            HostedView.Field<TextBox>(dialog, "RentalNameBox").Text = "Pine Court";
            HostedView.Field<TextBox>(dialog, "RentalAddressBox").Text = "1 Pine Court";
            HostedView.Field<TextBox>(dialog, "RentalOwner1Box").Text = "Carol";
            HostedView.Field<TextBox>(dialog, "RentalPercentage1Box").Text = "100";
            HostedView.Field<AutoCompleteBox>(dialog, "RentalIncomeBox").Text = "Oak:Rent";
        });
        HostedView.Click(s.Selector, "NewRentalButton");
        MainWindowDriver.WaitUntil(() => s.Selector.Buildings.Count == 3);

        RentBuilding pine = s.Selector.Buildings.Single(b => b.Name == "Pine Court");
        Assert.That(s.Selector.SelectedItem, Is.SameAs(pine));
        Assert.That(pine.TotalIncome, Is.EqualTo(900m), "Oak:Rent's 900.00");

        s.Money.Save(s.Database);
        RentBuilding saved = this.file.Reload().Buildings.Cast<RentBuilding>().Single(b => b.Name == "Pine Court");
        Assert.That((saved.Address, saved.OwnershipName1, saved.OwnershipPercentage1), Is.EqualTo(("1 Pine Court", "Carol", 100m)));
        Assert.That(saved.CategoryForIncome, Is.EqualTo(s.Money.Categories.FindCategory("Oak:Rent").Id));
        Assert.That(saved.CategoryForTaxes, Is.EqualTo(-1));
    }

    [AvaloniaTest]
    public void EditedBuildingIsSavedAndItsSummaryUpdated()
    {
        Shown s = this.ShowRentals();
        Pick(s, Maple(s).Years[2026]);
        string? error = null;
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
            HostedView.Field<TextBox>(dialog, "RentalPercentage1Box").Text = "lots");
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            error = HostedView.Field<TextBlock>(dialog, "RentalErrorText").Text;
            Assert.That(HostedView.Field<AutoCompleteBox>(dialog, "RentalInterestBox").Text, Is.EqualTo("Rental:Mortgage Interest"));
            HostedView.Field<TextBox>(dialog, "RentalPercentage1Box").Text = "50";
            HostedView.Field<TextBox>(dialog, "RentalPercentage2Box").Text = "50";
            // repairs no longer counted
            HostedView.Field<AutoCompleteBox>(dialog, "RentalRepairsBox").Text = string.Empty;
        });
        HostedView.Click(s.Selector, "EditRentalButton");
        MainWindowDriver.WaitUntil(() => s.Summary.TotalExpensesRepairs == 0);

        Assert.That(error, Does.Contain("lots"));
        // the same year, recomputed: 2,500.00 - 75.50 - 150.00 - 600.00 = 1,674.50, half each
        Assert.That((s.Summary.Year, s.Summary.TotalProfit, s.Summary.TotalProfitOwner1, s.Summary.TotalProfitOwner2), Is.EqualTo((2026, 1674.50m, 837.25m, 837.25m)));

        s.Money.Save(s.Database);
        RentBuilding saved = this.file.Reload().Buildings.Cast<RentBuilding>().Single(b => b.Name == "Maple Street");
        Assert.That((saved.OwnershipPercentage1, saved.OwnershipPercentage2, saved.CategoryForRepairs), Is.EqualTo((50m, 50m, -1)));
    }

    [AvaloniaTest]
    public void DeletedBuildingIsGoneAfterSaving()
    {
        Shown s = this.ShowRentals();
        Pick(s, Maple(s).Years[2025]);
        Assert.That(HostedView.Find<Button>(s.Selector, "DeleteRentalButton").IsEnabled, Is.False, "years come from the transactions");

        Pick(s, s.Selector.Buildings.Single(b => b.Name == "Oak Avenue"));
        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("Yes", seen);
        HostedView.Click(s.Selector, "DeleteRentalButton");
        Assert.That(seen.Single(), Is.EqualTo("Delete Oak Avenue"));
        Assert.That(s.Selector.Buildings.Select(b => b.Name), Is.EqualTo(new[] { "Maple Street" }));

        s.Money.Save(s.Database);
        Assert.That(this.file.Reload().Buildings.Cast<RentBuilding>().Where(b => !b.IsDeleted).Select(b => b.Name), Is.EqualTo(new[] { "Maple Street" }));
    }
}
