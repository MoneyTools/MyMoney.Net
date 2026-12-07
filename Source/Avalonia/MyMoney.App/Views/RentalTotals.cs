using System;
using System.Collections.Generic;
using System.Linq;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Views;

/// <summary>One income or expense of a rental building: a transaction, or the part of a split transaction, in one of its categories.</summary>
/// <param name="Transaction">The transaction it comes from.</param>
/// <param name="Split">The split it comes from, or null.</param>
/// <param name="Department">The department it counts in (Income, Taxes, Repairs, Maintenance, Management, Interest).</param>
/// <param name="Amount">Its amount: positive for income, negative for expenses.</param>
public sealed record RentPayment(Transaction Transaction, Split? Split, string Department, decimal Amount)
{
    /// <summary>The date of the transaction.</summary>
    public DateTime Date => this.Transaction.Date;

    /// <summary>The month it falls in, used to group the payments ("2026-03 March").</summary>
    public string Month => this.Date.ToString("yyyy-MM MMMM", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>The heading of the group it is listed in (its month, with the month's total, say); its month by default.</summary>
    public string Group
    {
        get => this.group ?? this.Month;
        init => this.group = value;
    }

    private readonly string? group;

    /// <summary>The account of the transaction.</summary>
    public string AccountName => this.Transaction.Account?.Name ?? string.Empty;

    /// <summary>The payee of the split, else of the transaction.</summary>
    public string PayeeName => this.Split?.Payee?.Name ?? this.Transaction.PayeeName ?? string.Empty;

    /// <summary>The full name of the category it is in.</summary>
    public string CategoryName => (this.Split?.Category ?? this.Transaction.Category)?.GetFullName() ?? string.Empty;

    /// <summary>The memo of the split, else of the transaction.</summary>
    public string Memo => (string.IsNullOrEmpty(this.Split?.Memo) ? this.Transaction.Memo : this.Split.Memo) ?? string.Empty;
}

/// <summary>
/// Totals rental buildings' incomes and expenses per year and department, as the core's
/// RentBuildings.AggregateBuildingInformation does (same matching and sums), with two differences: a department whose
/// category is not set (or deleted) totals zero instead of failing, and each building's years are rebuilt from scratch,
/// so a year with no transactions left goes away.
/// </summary>
public static class RentalTotals
{
    /// <summary>The departments in the order the core keeps them in a year (index 0 is the income).</summary>
    public static IReadOnlyList<string> Departments { get; } = ["Income", "Taxes", "Repairs", "Maintenance", "Management", "Interest"];

    /// <summary>The category id of each department of <paramref name="building"/>, in <see cref="Departments"/> order.</summary>
    public static int[] CategoryIds(RentBuilding building) =>
    [
        building.CategoryForIncome, building.CategoryForTaxes, building.CategoryForRepairs,
        building.CategoryForMaintenance, building.CategoryForManagement, building.CategoryForInterest,
    ];

    /// <summary>Recomputes the years of every building and returns the buildings that are not deleted, by name.</summary>
    public static IReadOnlyList<RentBuilding> Aggregate(MoneyData money)
    {
        List<RentBuilding> buildings = money.Buildings.Cast<RentBuilding>().Where(b => !b.IsDeleted)
            .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Transaction[] transactions = money.Transactions.Items;
        foreach (RentBuilding building in buildings)
        {
            Aggregate(money, building, transactions);
        }
        return buildings;
    }

    private static void Aggregate(MoneyData money, RentBuilding building, Transaction[] transactions)
    {
        building.Years ??= new SortedDictionary<int, RentalBuildingSingleYear>(new Walkabout.Utilities.DescendingComparer<int>());
        building.Years.Clear();
        Category?[] categories = CategoryIds(building).Select(id => Find(money, id)).ToArray();
        foreach (IGrouping<int, Transaction> year in transactions.Where(t => MatchAnyCategories(categories, t)).GroupBy(t => t.Date.Year).OrderBy(g => g.Key))
        {
            RentalBuildingSingleYear single = new RentalBuildingSingleYear(money, building, year.Key);
            for (int i = 0; i < Departments.Count; i++)
            {
                Category? category = categories[i];
                single.Departments.Add(new RentalBuildingSingleYearSingleDepartment
                {
                    Building = building,
                    Year = year.Key,
                    Name = Departments[i],
                    DepartmentCategory = category?.GetFullName() ?? string.Empty,
                    Total = category == null ? 0 : year.Sum(t => AmountIn(t, category)),
                });
            }
            single.ReCalculateYears();
            building.Years[year.Key] = single;
        }
    }

    /// <summary>
    /// The incomes and expenses of <paramref name="building"/>, in date order: of <paramref name="year"/> only when given,
    /// and of the department at <paramref name="department"/> (an index in <see cref="Departments"/>) only when given.
    /// Their amounts add up to the totals of <see cref="Aggregate(MoneyData)"/>.
    /// </summary>
    public static IReadOnlyList<RentPayment> Payments(MoneyData money, RentBuilding building, int? year, int? department)
    {
        Category?[] categories = CategoryIds(building).Select(id => Find(money, id)).ToArray();
        List<RentPayment> payments = [];
        foreach (Transaction t in money.Transactions.Items.Where(t => (year == null || t.Date.Year == year) && MatchAnyCategories(categories, t)).OrderBy(t => t.Date))
        {
            for (int i = 0; i < categories.Length; i++)
            {
                if (categories[i] is not Category category || (department != null && department != i))
                {
                    continue;
                }
                if (t.IsSplit)
                {
                    foreach (Split s in t.Splits.GetSplits().Where(s => s.Category != null && s.Category.IsDescendantOrMatching(category.Id)))
                    {
                        payments.Add(new RentPayment(t, s, Departments[i], s.Amount));
                    }
                }
                else if (t.Category.IsDescendantOrMatching(category.Id))
                {
                    payments.Add(new RentPayment(t, null, Departments[i], t.Amount));
                }
            }
        }
        return payments;
    }

    private static Category? Find(MoneyData money, int id) => money.Categories.FindCategoryById(id) is Category c && !c.IsDeleted ? c : null;

    /// <summary>The core's GetTotalAmountMatchingThisCategoryId: the transaction's amount, or its splits', in <paramref name="category"/>.</summary>
    private static decimal AmountIn(Transaction t, Category category)
    {
        if (t.Category == null)
        {
            return 0;
        }
        if (t.IsSplit)
        {
            return t.Splits.GetSplits().Where(s => s.Category != null && s.Category.IsDescendantOrMatching(category.Id)).Sum(s => s.Amount);
        }
        return t.Category.IsDescendantOrMatching(category.Id) ? t.Amount : 0;
    }

    /// <summary>The core's MatchAnyCategories: a non-zero transaction (or split) in one of the building's categories.</summary>
    private static bool MatchAnyCategories(Category?[] categories, Transaction t)
    {
        if (t.Category == null || t.Amount == 0)
        {
            return false;
        }
        List<int> ids = categories.OfType<Category>().Select(c => c.Id).ToList();
        if (t.IsSplit)
        {
            return t.Splits.GetSplits().Any(s => s.Amount != 0 && s.Category != null && s.Category.IsDescendantOrMatching(ids));
        }
        return t.Category.IsDescendantOrMatching(ids);
    }
}
