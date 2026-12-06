using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>
/// The categories as a tree. Typing in the filter lists the matching categories by full name instead
/// ("groc" finds "Food:Groceries").
/// </summary>
public partial class CategoriesSelector : UserControl
{
    private MoneyData? money;

    /// <summary>Creates the selector.</summary>
    public CategoriesSelector()
    {
        this.InitializeComponent();
    }

    /// <summary>Raised when a category is picked.</summary>
    public event Action<Category>? Selected;

    /// <summary>The open file, or null.</summary>
    public MoneyData? Money
    {
        get => this.money;
        set
        {
            this.money = value;
            this.Refresh();
        }
    }

    /// <summary>Lists the categories again (after one is added or renamed).</summary>
    public void Refresh()
    {
        string filter = this.FilterBox.Text?.Trim() ?? string.Empty;
        if (this.money == null)
        {
            this.CategoryTree.ItemsSource = null;
        }
        else if (filter.Length == 0)
        {
            this.CategoryTree.ItemsSource = this.money.Categories.GetRootCategories();
        }
        else
        {
            // flat list of matches, each shown by its label; the tree template shows their subcategories too
            List<Category> matches = this.money.Categories.GetCategories()
                .Where(c => c.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                .Where(c => c.ParentCategory == null || !c.ParentCategory.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
                .ToList();
            this.CategoryTree.ItemsSource = matches;
        }
    }

    /// <summary>Raised to edit a category's properties (null: a new category).</summary>
    public event Action<Category?>? EditRequested;

    /// <summary>The selected category, or null.</summary>
    public Category? SelectedCategory
    {
        get => this.CategoryTree.SelectedItem as Category;
        set => this.CategoryTree.SelectedItem = value;
    }

    private void OnPropertiesClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (this.SelectedCategory is Category category)
        {
            this.EditRequested?.Invoke(category);
        }
    }

    private void OnNewCategoryClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => this.EditRequested?.Invoke(null);

    private void OnDoubleTapped(object? sender, Avalonia.Input.TappedEventArgs e) => this.OnPropertiesClick(sender, e);

    private void OnFilterChanged(object? sender, TextChangedEventArgs e) => this.Refresh();

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (this.CategoryTree.SelectedItem is Category category)
        {
            this.Selected?.Invoke(category);
        }
    }
}
