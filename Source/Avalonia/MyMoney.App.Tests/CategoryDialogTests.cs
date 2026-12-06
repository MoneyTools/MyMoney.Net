using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>The category properties dialog, from the category tree's context menu.</summary>
public class CategoryDialogTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static void ClickContextItem(MainWindowDriver app, string header)
    {
        TreeView tree = app.Get<TreeView>("CategoryTree");
        tree.ContextMenu!.Items.OfType<MenuItem>().Single(i => (string?)i.Header == header).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.Settle();
    }

    private static T Field<T>(Window dialog, string name) where T : Control
        => dialog.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaTest]
    public void EditsAreSavedAndTheTypeReachesSubcategories()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("CATEGORIES");
        Category food = app.Money.Categories.FindCategory("Food");
        app.Get<TreeView>("CategoryTree").SelectedItem = food;
        MainWindowDriver.Settle();

        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            Assert.That(Field<TextBox>(dialog, "NameBox").Text, Is.EqualTo("Food"));
            Field<ComboBox>(dialog, "TypeBox").SelectedItem = CategoryType.Savings;
            Field<ComboBox>(dialog, "RecurringBox").SelectedItem = CalendarRange.Monthly;
            Field<TextBox>(dialog, "ColorBox").Text = "#336699";
            Field<TextBox>(dialog, "DescriptionBox").Text = "Groceries and restaurants";
            AutoCompleteBox tax = Field<AutoCompleteBox>(dialog, "TaxCategoryBox");
            tax.Text = tax.ItemsSource!.Cast<string>().First(t => t.Contains("Charity", StringComparison.OrdinalIgnoreCase) || t.Contains("contribution", StringComparison.OrdinalIgnoreCase));
        });
        ClickContextItem(app, "_Properties…");
        app.Click("SaveButton");

        MoneyData reloaded = this.file.Reload();
        Category saved = reloaded.Categories.FindCategory("Food");
        Assert.That(saved.Type, Is.EqualTo(CategoryType.Savings));
        Assert.That(saved.Frequency, Is.EqualTo(CalendarRange.Monthly));
        Assert.That(saved.Color, Is.EqualTo("#ff336699"));
        Assert.That(saved.Description, Is.EqualTo("Groceries and restaurants"));
        Assert.That(saved.TaxRefNum, Is.GreaterThan(0));
        Assert.That(reloaded.Categories.FindCategory("Food:Groceries").Type, Is.EqualTo(CategoryType.Savings), "subcategories follow");
    }

    [AvaloniaTest]
    public void BadValuesAreRefusedInTheDialog()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("CATEGORIES");
        app.Get<TreeView>("CategoryTree").SelectedItem = app.Money.Categories.FindCategory("Salary");
        MainWindowDriver.Settle();

        string? error = null;
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog => Field<TextBox>(dialog, "ColorBox").Text = "not a color");
        // the dialog stays open after the refused OK: read its error, then cancel
        MainWindowDriver.AnswerNextDialog("Cancel", beforeAnswer: dialog => error = Field<TextBlock>(dialog, "ErrorText").Text);
        ClickContextItem(app, "_Properties…");
        Assert.That(error, Does.Contain("not a color"));
        Assert.That(app.Money.Categories.FindCategory("Salary").Color, Is.Null.Or.Empty);
    }

    [AvaloniaTest]
    public void NewCategoryFromTheTree()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.OpenSection("CATEGORIES");
        MainWindowDriver.AnswerNextDialog("OK", beforeAnswer: dialog =>
        {
            Field<TextBox>(dialog, "NameBox").Text = "Travel:Hotels";
            Field<ComboBox>(dialog, "TypeBox").SelectedItem = CategoryType.Expense;
        });
        ClickContextItem(app, "_New category…");
        Assert.That(app.Money.Categories.FindCategory("Travel:Hotels")?.Type, Is.EqualTo(CategoryType.Expense));
        Assert.That(app.Get<TreeView>("CategoryTree").SelectedItem, Is.SameAs(app.Money.Categories.FindCategory("Travel:Hotels")));
    }
}
