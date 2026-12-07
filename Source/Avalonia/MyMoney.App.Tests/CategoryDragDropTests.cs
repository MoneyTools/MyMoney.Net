using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MyMoney.App.Selectors;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>
/// Moving and merging categories in the category tree: drag and drop (Ctrl/Cmd merges), Merge…, Move to top
/// level and Delete…, checked against the file saved and reloaded. The sample has Food:Groceries (two
/// transactions), Salary and Utilities:Power.
/// </summary>
public class CategoryDragDropTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static MainWindowDriver Open(string path)
    {
        MainWindowDriver app = new MainWindowDriver(path);
        app.OpenSection("CATEGORIES");
        MainWindowDriver.Settle();
        return app;
    }

    private static TreeView Tree(MainWindowDriver app) => app.Get<TreeView>("CategoryTree");

    /// <summary>The middle of <paramref name="category"/>'s row, expanding the tree down to it.</summary>
    private static Point RowCenter(MainWindowDriver app, Category category)
    {
        List<Category> path = [];
        for (Category? c = category; c != null; c = c.ParentCategory)
        {
            path.Insert(0, c);
        }
        ItemsControl parent = Tree(app);
        TreeViewItem? item = null;
        foreach (Category c in path)
        {
            item = (TreeViewItem)parent.ContainerFromItem(c)!;
            if (c != category)
            {
                item.IsExpanded = true;
                MainWindowDriver.Settle();
            }
            parent = item;
        }
        Control header = item!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == category.Label);
        return header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), app.Window)!.Value;
    }

    /// <summary>Drags <paramref name="source"/> to <paramref name="to"/> as the platform would (enter, over, drop).</summary>
    private static DragDropEffects DragTo(MainWindowDriver app, Category source, Point to, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        DataTransfer data = new DataTransfer();
        data.Add(DataTransferItem.Create(DataFormat.CreateInProcessFormat<Category>("MyMoneyCategory"), source));
        // what the tree's DragOver says the drop would do (the cursor the user sees)
        DragDropEffects over = DragDropEffects.None;
        EventHandler<DragEventArgs> watch = (_, e) => over = e.DragEffects;
        Tree(app).AddHandler(DragDrop.DragOverEvent, watch, RoutingStrategies.Bubble, handledEventsToo: true);
        app.Window.DragDrop(to, RawDragEventType.DragEnter, data, DragDropEffects.Move | DragDropEffects.Copy, modifiers);
        app.Window.DragDrop(to, RawDragEventType.DragOver, data, DragDropEffects.Move | DragDropEffects.Copy, modifiers);
        Tree(app).RemoveHandler(DragDrop.DragOverEvent, watch);
        app.Window.DragDrop(to, RawDragEventType.Drop, data, DragDropEffects.Move | DragDropEffects.Copy, modifiers);
        MainWindowDriver.Settle();
        return over;
    }

    private static int CountIn(MoneyData money, string category)
        => money.Transactions.GetTransactionsByCategory(money.Categories.FindCategory(category), null).Count;

    [AvaloniaTest]
    public void DraggingOntoACategoryMovesItUnderIt()
    {
        MainWindowDriver app = Open(this.file.Path);
        Category groceries = app.Money.Categories.FindCategory("Food:Groceries");
        groceries.Color = "#ff112233";
        Category utilities = app.Money.Categories.FindCategory("Utilities");

        Assert.That(DragTo(app, groceries, RowCenter(app, utilities)), Is.EqualTo(DragDropEffects.Move));

        Category moved = app.Money.Categories.FindCategory("Utilities:Groceries");
        Assert.That(moved, Is.Not.Null);
        Assert.That(Tree(app).SelectedItem, Is.SameAs(moved), "the moved category is picked");
        Assert.That(app.Caption, Does.Contain("Groceries"));
        Assert.That(app.Rows, Has.Count.EqualTo(2), "its transactions are shown");
        Assert.That(app.Status, Is.EqualTo("Moved Food:Groceries to Utilities:Groceries"));
        Assert.That(app.Money.Categories.FindCategory("Food:Groceries"), Is.Null);
        Assert.That(app.Money.Categories.FindCategory("Groceries"), Is.Null, "the deleted category doesn't answer for its bare label");

        app.Click("SaveButton");
        MoneyData reloaded = this.file.Reload();
        Assert.That(CountIn(reloaded, "Utilities:Groceries"), Is.EqualTo(2));
        Assert.That(reloaded.Categories.FindCategory("Food:Groceries"), Is.Null);
        Assert.That(reloaded.Categories.FindCategory("Utilities:Groceries").Color, Is.EqualTo("#ff112233"), "the properties move with it");
        Assert.That(reloaded.Categories.FindCategory("Food"), Is.Not.Null, "the old parent stays");
    }

    [AvaloniaTest]
    public void CtrlDragMergesIntoTheTarget()
    {
        MainWindowDriver app = Open(this.file.Path);
        Category groceries = app.Money.Categories.FindCategory("Food:Groceries");
        Category power = app.Money.Categories.FindCategory("Utilities:Power");

        Assert.That(DragTo(app, groceries, RowCenter(app, power), RawInputModifiers.Control), Is.EqualTo(DragDropEffects.Copy));
        Assert.That(app.Status, Is.EqualTo("Merged Food:Groceries into Utilities:Power"));
        Assert.That(Tree(app).SelectedItem, Is.SameAs(power));

        app.Click("SaveButton");
        MoneyData reloaded = this.file.Reload();
        Assert.That(CountIn(reloaded, "Utilities:Power"), Is.EqualTo(2));
        Assert.That(reloaded.Categories.FindCategory("Food:Groceries"), Is.Null);
    }

    [AvaloniaTest]
    public void MovingAParentTakesItsSubcategoriesEvenEmptyOnes()
    {
        using SampleFile withMore = new SampleFile(m => m.Categories.GetOrCreateCategory("Food:Groceries:Organic", CategoryType.Expense));
        MainWindowDriver app = Open(withMore.Path);
        Category food = app.Money.Categories.FindCategory("Food");

        Assert.That(app.Get<CategoriesSelector>("Categories").Drop(food, app.Money.Categories.FindCategory("Utilities"), merge: false), Is.True);
        app.Click("SaveButton");

        MoneyData reloaded = withMore.Reload();
        Assert.That(CountIn(reloaded, "Utilities:Food:Groceries"), Is.EqualTo(2));
        Assert.That(reloaded.Categories.FindCategory("Utilities:Food:Groceries:Organic"), Is.Not.Null, "WPF would drop it: it has no transactions");
        Assert.That(reloaded.Categories.FindCategory("Food"), Is.Null);
        Assert.That(reloaded.Categories.FindCategory("Food:Groceries:Organic"), Is.Null);
    }

    [AvaloniaTest]
    public void DroppingOnEmptySpaceOrMoveToTopLevelPromotesIt()
    {
        MainWindowDriver app = Open(this.file.Path);
        Category groceries = app.Money.Categories.FindCategory("Food:Groceries");
        TreeView tree = Tree(app);
        Point empty = tree.TranslatePoint(new Point(tree.Bounds.Width / 2, tree.Bounds.Height - 5), app.Window)!.Value;

        Assert.That(DragTo(app, groceries, empty), Is.EqualTo(DragDropEffects.Move));
        Assert.That(app.Money.Categories.FindCategory("Groceries"), Is.Not.Null);
        Assert.That(CountIn(app.Money, "Groceries"), Is.EqualTo(2));
        Assert.That(app.Money.Categories.FindCategory("Food:Groceries"), Is.Null, "the old name is gone from the index");

        tree.SelectedItem = app.Money.Categories.FindCategory("Utilities:Power");
        MainWindowDriver.Settle();
        ClickContextItem(app, "MoveToTopItem");
        app.Click("SaveButton");
        MoneyData reloaded = this.file.Reload();
        Assert.That(reloaded.Categories.FindCategory("Power"), Is.Not.Null);
        Assert.That(reloaded.Categories.FindCategory("Utilities:Power"), Is.Null);
    }

    [AvaloniaTest]
    public void ACategoryCantGoInsideItself()
    {
        MainWindowDriver app = Open(this.file.Path);
        Category food = app.Money.Categories.FindCategory("Food");
        Category groceries = app.Money.Categories.FindCategory("Food:Groceries");

        Assert.That(DragTo(app, food, RowCenter(app, groceries)), Is.EqualTo(DragDropEffects.None), "the drag shows it can't drop there");
        Assert.That(app.Get<CategoriesSelector>("Categories").Drop(food, groceries, merge: true), Is.False);
        Assert.That(app.Status, Is.EqualTo("'Food:Groceries' is inside 'Food'."));
        Assert.That(app.Money.Categories.FindCategory("Food:Groceries"), Is.SameAs(groceries));
        Assert.That(CountIn(app.Money, "Food:Groceries"), Is.EqualTo(2));
    }

    [AvaloniaTest]
    public void MergeIntoAsksForTheCategory()
    {
        MainWindowDriver app = Open(this.file.Path);
        Tree(app).SelectedItem = app.Money.Categories.FindCategory("Food:Groceries");
        MainWindowDriver.Settle();

        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            AutoCompleteBox box = dialog.GetVisualDescendants().OfType<AutoCompleteBox>().Single(b => b.Name == "CategoryBox");
            seen.AddRange(box.ItemsSource!.Cast<string>());
            box.Text = "Salary";
        });
        ClickContextItem(app, "MergeCategoryItem");

        Assert.That(seen, Does.Contain("Salary").And.Contain("Food").And.Not.Contain("Food:Groceries"), "not itself");
        app.Click("SaveButton");
        MoneyData reloaded = this.file.Reload();
        Assert.That(CountIn(reloaded, "Salary"), Is.EqualTo(3));
    }

    [AvaloniaTest]
    public void DeletingACategoryInUseMergesItFirst()
    {
        MainWindowDriver app = Open(this.file.Path);
        TreeView tree = Tree(app);
        // unused: deleted straight away
        tree.SelectedItem = app.Money.Categories.FindCategory("Utilities:Power");
        MainWindowDriver.Settle();
        ClickContextItem(app, "DeleteCategoryItem");
        Assert.That(app.Status, Is.EqualTo("Deleted Utilities:Power"));
        Assert.That(MyMoney.App.Dialogs.Modal.OpenDialogs, Is.Empty);

        // in use: asks where its transactions go
        tree.SelectedItem = app.Money.Categories.FindCategory("Food:Groceries");
        MainWindowDriver.Settle();
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            Assert.That(dialog.Title, Is.EqualTo("Delete Category"));
            dialog.GetVisualDescendants().OfType<AutoCompleteBox>().Single(b => b.Name == "CategoryBox").Text = "Utilities";
        });
        ClickContextItem(app, "DeleteCategoryItem");

        app.Click("SaveButton");
        MoneyData reloaded = this.file.Reload();
        Assert.That(reloaded.Categories.FindCategory("Utilities:Power"), Is.Null);
        Assert.That(reloaded.Categories.FindCategory("Food:Groceries"), Is.Null);
        Assert.That(CountIn(reloaded, "Utilities"), Is.EqualTo(2));
    }

    [AvaloniaTest]
    public void MergingFollowsLoanCategories()
    {
        MainWindowDriver app = Open(this.file.Path);
        Account mortgage = app.Money.Accounts.FindAccount("Mortgage");
        mortgage.CategoryForInterest = app.Money.Categories.FindCategory("Utilities:Power");

        Assert.That(app.Get<CategoriesSelector>("Categories").Drop(app.Money.Categories.FindCategory("Utilities"), app.Money.Categories.FindCategory("Food"), merge: true), Is.True);
        Assert.That(mortgage.CategoryForInterest?.Name, Is.EqualTo("Food:Power"));
    }

    private static void ClickContextItem(MainWindowDriver app, string name)
    {
        Tree(app).ContextMenu!.Items.OfType<MenuItem>().Single(i => i.Name == name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();
    }
}
