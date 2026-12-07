using System.Collections.Generic;
using System.Linq;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>
/// Moving and merging categories, ported from the WPF CategoriesControl (drag and drop, Merge, Delete).
/// Merging re-categorizes every transaction and split in the source (subcategories included) and deletes it.
/// </summary>
public static class CategoryEdits
{
    /// <summary>Why <paramref name="source"/> can't be merged into or moved under <paramref name="target"/>, or null if it can.</summary>
    public static string? Refusal(Category source, Category? target)
    {
        if (source.Type == CategoryType.Transfer)
        {
            return $"'{source.Name}' is a built-in category.";
        }
        if (target == null)
        {
            return null;
        }
        if (target == source)
        {
            return null; // a no-op, not an error
        }
        if (source.Contains(target))
        {
            return $"'{target.Name}' is inside '{source.Name}'.";
        }
        return null;
    }

    /// <summary>
    /// Moves <paramref name="source"/> under <paramref name="target"/> (null: to the top level), as WPF's drag does:
    /// the category is re-created under its new parent and merged into it. Unlike WPF, subcategories without
    /// transactions move too, and the new category keeps the source's properties. Returns the moved category,
    /// or null if nothing moved.
    /// </summary>
    public static Category? Move(MoneyData money, Category source, Category? target)
    {
        if (Refusal(source, target) != null || target == source || source.ParentCategory == target)
        {
            return null;
        }
        string newName = target == null ? source.Label : Category.Combine(target.Name, source.Label);
        if (string.IsNullOrEmpty(newName) || newName == source.Name)
        {
            return null;
        }
        bool existed = money.Categories.FindCategory(newName) != null;
        Category moved = money.Categories.GetOrCreateCategory(newName, source.Type);
        if (!existed)
        {
            CopyProperties(source, moved);
        }
        // the empty subcategories too (ReParent creates them, with their properties)
        foreach (Category child in Descendants(source).ToList())
        {
            money.Categories.ReParent(child, source, moved);
        }
        Merge(money, source, moved);
        return moved;
    }

    /// <summary>
    /// Re-categorizes everything in <paramref name="source"/> (subcategories included) as <paramref name="target"/>
    /// and deletes <paramref name="source"/>, as WPF's Merge does. Loan accounts using it follow too.
    /// </summary>
    public static bool Merge(MoneyData money, Category source, Category target)
    {
        if (Refusal(source, target) != null || source == target)
        {
            return false;
        }
        // no Categories.BeginUpdate: the deletion must reach the container while the source still has its
        // parent (and so its full name), or the container drops the wrong name from its index
        money.Transactions.BeginUpdate(true);
        try
        {
            foreach (Transaction t in money.Transactions.GetTransactionsByCategory(source, null))
            {
                t.ReCategorize(source, target);
            }
            foreach (Account a in money.Accounts.GetAccounts(false))
            {
                if (a.CategoryForPrincipal != null && source.Contains(a.CategoryForPrincipal))
                {
                    a.CategoryForPrincipal = money.Categories.ReParent(a.CategoryForPrincipal, source, target);
                }
                if (a.CategoryForInterest != null && source.Contains(a.CategoryForInterest))
                {
                    a.CategoryForInterest = money.Categories.ReParent(a.CategoryForInterest, source, target);
                }
            }
            Delete(money, source);
        }
        finally
        {
            money.Transactions.EndUpdate();
        }
        return true;
    }

    /// <summary>
    /// Deletes <paramref name="category"/> and its subcategories, as WPF does with <c>OnDelete</c>, then repairs the
    /// core's name index: detaching a deleted category from its parent renames it to its bare label, and the
    /// rename points that name at the deleted category (so "Food:Groceries", deleted, would answer for
    /// "Groceries"). Fixing <c>Category.RemoveSubcategory</c> in the WPF source would make this unnecessary.
    /// </summary>
    public static void Delete(MoneyData money, Category category)
    {
        List<Category> deleted = [category, .. Descendants(category)];
        category.OnDelete();
        foreach (Category d in deleted)
        {
            if (money.Categories.FindCategory(d.Name) == d)
            {
                money.Categories.RemoveCategory(d); // drops the index entry; it is already deleted
            }
        }
        foreach (Category live in money.Categories.GetCategories())
        {
            if (money.Categories.FindCategory(live.Name) != live)
            {
                money.Categories.OnNameChanged(live, null, live.Name);
            }
        }
    }

    private static IEnumerable<Category> Descendants(Category category)
    {
        foreach (Category child in category.Subcategories ?? [])
        {
            yield return child;
            foreach (Category grandChild in Descendants(child))
            {
                yield return grandChild;
            }
        }
    }

    private static void CopyProperties(Category from, Category to)
    {
        to.Color = from.Color;
        to.Budget = from.Budget;
        to.Frequency = from.Frequency;
        to.Description = from.Description;
        to.TaxRefNum = from.TaxRefNum;
    }
}
