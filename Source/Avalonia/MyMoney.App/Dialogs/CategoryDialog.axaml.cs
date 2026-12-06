using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Walkabout.Data;
using Walkabout.Taxes;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Dialogs;

/// <summary>
/// A category's properties: name, type, recurrence, color, tax category and description. Ported from the WPF
/// CategoryDialog: OK applies them to the category named (creating it if the name is new).
/// </summary>
public partial class CategoryDialog : Window
{
    private static readonly CategoryType[] Types = [CategoryType.None, CategoryType.Income, CategoryType.Expense, CategoryType.Savings, CategoryType.Investments];

    private static readonly CalendarRange[] Ranges =
    [
        CalendarRange.None, CalendarRange.Never, CalendarRange.Daily, CalendarRange.Weekly, CalendarRange.BiWeekly, CalendarRange.Monthly,
        CalendarRange.BiMonthly, CalendarRange.TriMonthly, CalendarRange.Quarterly, CalendarRange.SemiAnnually, CalendarRange.Annually, CalendarRange.BiAnnually,
    ];

    private readonly MoneyData? money;
    private readonly Dictionary<string, TaxCategory> taxCategories = new Dictionary<string, TaxCategory>(StringComparer.OrdinalIgnoreCase);
    private Category? result;

    public CategoryDialog()
    {
        this.InitializeComponent();
        this.TypeBox.ItemsSource = Types;
        this.RecurringBox.ItemsSource = Ranges;
    }

    private CategoryDialog(MoneyData money, Category? category)
        : this()
    {
        this.money = money;
        // the categories a TXF export can use (level 2), shown as "Form: Name"
        foreach (TaxCategory tc in new TaxCategoryCollection().Where(tc => tc.Level == 2))
        {
            this.taxCategories.TryAdd(Label(tc), tc);
        }
        this.TaxCategoryBox.ItemsSource = this.taxCategories.Keys.Order(StringComparer.CurrentCultureIgnoreCase).ToList();

        this.Title = category == null ? "New category" : "Category properties";
        this.NameBox.Text = category?.Name ?? string.Empty;
        this.TypeBox.SelectedItem = category?.Type ?? CategoryType.Expense;
        this.RecurringBox.SelectedItem = Ranges.Contains(category?.Frequency ?? CalendarRange.None) ? category?.Frequency ?? CalendarRange.None : CalendarRange.None;
        this.ColorBox.Text = category?.Color ?? string.Empty;
        this.DescriptionBox.Text = category?.Description ?? string.Empty;
        if (category is { TaxRefNum: > 0 } && new TaxCategoryCollection().Find(category.TaxRefNum) is TaxCategory current)
        {
            this.TaxCategoryBox.Text = Label(current);
        }
        this.Opened += (_, _) => this.NameBox.Focus();
    }

    private static string Label(TaxCategory tc) => string.IsNullOrEmpty(tc.FormName) ? tc.Name : $"{tc.FormName}: {tc.Name}";

    /// <summary>Shows the properties of <paramref name="category"/> (or a new category when null); returns the category saved, or null if cancelled.</summary>
    public static async Task<Category?> EditAsync(MoneyData money, Category? category)
    {
        CategoryDialog dialog = new CategoryDialog(money, category);
        await Modal.ShowAsync(dialog);
        return dialog.result;
    }

    private void OnColorChanged(object? sender, TextChangedEventArgs e)
        => this.ColorSwatch.Background = Color.TryParse(this.ColorBox.Text?.Trim(), out Color color) ? new SolidColorBrush(color) : null;

    private void ShowError(string message)
    {
        this.ErrorText.Text = message;
        this.ErrorText.IsVisible = true;
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (this.money == null)
        {
            return;
        }
        string name = this.NameBox.Text?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.StartsWith('['))
        {
            this.ShowError("Type a category name (names can't start with '[').");
            return;
        }
        string color = this.ColorBox.Text?.Trim() ?? string.Empty;
        if (color.Length > 0 && !Color.TryParse(color, out _))
        {
            this.ShowError($"'{color}' is not a color: use #RRGGBB, or a name such as Teal.");
            return;
        }
        string tax = this.TaxCategoryBox.Text?.Trim() ?? string.Empty;
        TaxCategory? taxCategory = null;
        if (tax.Length > 0 && !this.taxCategories.TryGetValue(tax, out taxCategory))
        {
            this.ShowError($"'{tax}' is not a tax category: pick one from the list, or leave it empty.");
            return;
        }

        CategoryType type = this.TypeBox.SelectedItem as CategoryType? ?? CategoryType.None;
        this.money.Categories.BeginUpdate(true);
        try
        {
            Category category = this.money.Categories.GetOrCreateCategory(name, type);
            category.Frequency = this.RecurringBox.SelectedItem as CalendarRange? ?? CalendarRange.None;
            category.TaxRefNum = taxCategory?.RefNum ?? 0;
            category.Description = this.DescriptionBox.Text ?? string.Empty;
            category.Color = color.Length > 0 ? Color.Parse(color).ToString() : string.Empty;
            if (category.Type != type)
            {
                category.Type = type;
                PropagateType(category);
            }
            this.result = category;
        }
        finally
        {
            this.money.Categories.EndUpdate();
        }
        this.Close();
    }

    /// <summary>Subcategories take their parent's type, as in WPF.</summary>
    private static void PropagateType(Category category)
    {
        if (category.Subcategories != null)
        {
            foreach (Category child in category.Subcategories)
            {
                child.Type = category.Type;
                PropagateType(child);
            }
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => this.Close();
}
