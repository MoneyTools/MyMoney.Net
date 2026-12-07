using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Dialogs;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Selectors;

/// <summary>
/// The categories as a tree. Typing in the filter lists the matching categories by full name instead
/// ("groc" finds "Food:Groceries"). Drag a category onto another to move it under it, or onto empty space to
/// move it to the top level; hold Ctrl (Cmd on macOS) to merge it into the other instead, as in WPF.
/// </summary>
public partial class CategoriesSelector : UserControl
{
    private MoneyData? money;

    /// <summary>Creates the selector.</summary>
    /// <summary>The drag data: a category, within this process.</summary>
    private static readonly DataFormat<Category> CategoryFormat = DataFormat.CreateInProcessFormat<Category>("MyMoneyCategory");

    private PointerPressedEventArgs? pressed;
    private Category? pressedCategory;

    public CategoriesSelector()
    {
        this.InitializeComponent();
        this.CategoryTree.AddHandler(PointerPressedEvent, this.OnTreePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        this.CategoryTree.AddHandler(PointerMovedEvent, this.OnTreePointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        this.CategoryTree.AddHandler(PointerReleasedEvent, (_, _) => this.pressed = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        this.CategoryTree.AddHandler(DragDrop.DragOverEvent, this.OnDragOver);
        this.CategoryTree.AddHandler(DragDrop.DropEvent, this.OnDrop);
    }

    /// <summary>Raised with a message for the status bar (a refused move, say).</summary>
    public event Action<string>? Message;

    /// <summary>Raised after categories were moved, merged or deleted (transactions changed category).</summary>
    public event Action? CategoriesChanged;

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

    // ---------------------------------------------------------------- merge, move, delete

    /// <summary>
    /// Drops <paramref name="source"/> on <paramref name="target"/> (null: empty space): merges it into the target
    /// when <paramref name="merge"/>, else moves it under the target (or to the top level). Returns whether anything changed.
    /// </summary>
    public bool Drop(Category source, Category? target, bool merge)
    {
        if (this.money == null)
        {
            return false;
        }
        if (CategoryEdits.Refusal(source, target) is string refusal)
        {
            this.Message?.Invoke(refusal);
            return false;
        }
        string name = source.Name; // a deleted category's name loses its parent
        Category? result;
        if (merge)
        {
            result = target != null && CategoryEdits.Merge(this.money, source, target) ? target : null;
        }
        else
        {
            result = CategoryEdits.Move(this.money, source, target);
        }
        if (result == null)
        {
            return false;
        }
        this.AfterChange(result, merge ? $"Merged {name} into {result.Name}" : $"Moved {name} to {result.Name}");
        return true;
    }

    private void AfterChange(Category? select, string message)
    {
        this.Refresh();
        this.CategoriesChanged?.Invoke();
        if (select != null)
        {
            this.ExpandTo(select);
            this.SelectedCategory = select;
        }
        this.Message?.Invoke(message);
    }

    /// <summary>Opens the tree down to <paramref name="category"/>'s parent so it can be selected.</summary>
    private void ExpandTo(Category category)
    {
        List<Category> path = [];
        for (Category? c = category.ParentCategory; c != null; c = c.ParentCategory)
        {
            path.Insert(0, c);
        }
        ItemsControl parent = this.CategoryTree;
        foreach (Category c in path)
        {
            if (parent.ContainerFromItem(c) is not TreeViewItem item)
            {
                return;
            }
            item.IsExpanded = true;
            item.UpdateLayout();
            parent = item;
        }
    }

    /// <summary>Merges the selected category into one the user picks (WPF's Merge).</summary>
    public async Task MergeSelectedAsync()
    {
        if (this.money != null && this.SelectedCategory is Category source && CategoryEdits.Refusal(source, null) == null)
        {
            if (await MergeCategoryDialog.PickAsync(this.money, source) is Category target)
            {
                this.Drop(source, target, merge: true);
            }
        }
    }

    /// <summary>
    /// Deletes the selected category, as WPF does: one in use is first merged into a category the user picks.
    /// </summary>
    public async Task DeleteSelectedAsync()
    {
        if (this.money == null || this.SelectedCategory is not Category source)
        {
            return;
        }
        if (CategoryEdits.Refusal(source, null) is string refusal)
        {
            this.Message?.Invoke(refusal);
            return;
        }
        if (this.money.Transactions.GetTransactionsByCategory(source, null).Count > 0)
        {
            if (await MergeCategoryDialog.PickAsync(this.money, source, "Delete Category") is Category target)
            {
                this.Drop(source, target, merge: true);
            }
            return;
        }
        Category? parent = source.ParentCategory;
        string name = source.Name;
        CategoryEdits.Delete(this.money, source);
        this.AfterChange(parent, $"Deleted {name}");
    }

    private async void OnMergeClick(object? sender, RoutedEventArgs e) => await this.MergeSelectedAsync();

    private async void OnDeleteClick(object? sender, RoutedEventArgs e) => await this.DeleteSelectedAsync();

    private void OnMoveToTopClick(object? sender, RoutedEventArgs e)
    {
        if (this.SelectedCategory is Category source && source.ParentCategory != null)
        {
            this.Drop(source, null, merge: false);
        }
    }

    // ---------------------------------------------------------------- drag and drop

    private static Category? CategoryAt(object? source)
        => (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext as Category;

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        this.pressed = null;
        if (e.GetCurrentPoint(this.CategoryTree).Properties.IsLeftButtonPressed && CategoryAt(e.Source) is Category category)
        {
            this.pressed = e;
            this.pressedCategory = category;
        }
    }

    private async void OnTreePointerMoved(object? sender, PointerEventArgs e)
    {
        if (this.pressed is not PointerPressedEventArgs pressed || this.pressedCategory is not Category category)
        {
            return;
        }
        Point start = pressed.GetPosition(this.CategoryTree), now = e.GetPosition(this.CategoryTree);
        if (Math.Abs(now.X - start.X) < 4 && Math.Abs(now.Y - start.Y) < 4)
        {
            return;
        }
        this.pressed = null;
        DataTransfer data = new DataTransfer();
        data.Add(DataTransferItem.Create(CategoryFormat, category));
        await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Move | DragDropEffects.Copy);
    }

    /// <summary>Ctrl (Cmd on macOS) merges, as WPF's copy-drag does.</summary>
    private static bool IsMerge(KeyModifiers modifiers) => (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        Category? source = e.DataTransfer.TryGetValue(CategoryFormat);
        Category? target = CategoryAt(e.Source);
        bool merge = IsMerge(e.KeyModifiers);
        bool allowed = source != null && CategoryEdits.Refusal(source, target) == null && target != source && (!merge || target != null);
        e.DragEffects = !allowed ? DragDropEffects.None : merge ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(CategoryFormat) is Category source)
        {
            Category? target = CategoryAt(e.Source);
            bool merge = IsMerge(e.KeyModifiers);
            if (!merge || target != null)
            {
                this.Drop(source, target, merge);
            }
            e.Handled = true;
        }
    }
}
