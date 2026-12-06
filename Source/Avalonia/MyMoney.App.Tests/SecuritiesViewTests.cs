using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MyMoney.App.Views;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>View > Securities.</summary>
public class SecuritiesViewTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private static SecuritiesView Open(MainWindowDriver app)
    {
        app.ClickMenu("MenuViewSecurities");
        SecuritiesView view = app.Get<SecuritiesView>("SecuritiesPane");
        Assert.That(view.IsVisible, Is.True);
        return view;
    }

    [AvaloniaTest]
    public void ListsHeldSecuritiesOrAll()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        SecuritiesView view = Open(app);
        Assert.That(view.Securities.Select(s => s.Symbol), Is.EqualTo(new[] { "MSFT" }), "only held securities by default");

        app.Get<CheckBox>("ShowAllSecuritiesBox").IsChecked = true;
        MainWindowDriver.Settle();
        Assert.That(view.Securities.Select(s => s.Symbol), Is.EquivalentTo(new[] { "MSFT", "VTI" }));

        app.Get<TextBox>("SecurityFilterBox").Text = "total";
        MainWindowDriver.Settle();
        Assert.That(view.Securities.Select(s => s.Symbol), Is.EqualTo(new[] { "VTI" }));
    }

    [AvaloniaTest]
    public void EditsAreSaved()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        SecuritiesView view = Open(app);
        DataGrid grid = app.Get<DataGrid>("SecurityGrid");
        Security msft = view.Securities.Single();

        Assert.That(app.EditCell(grid, msft, "Price", "475.25"), Is.True);
        Assert.That(app.EditCell(grid, msft, "Name", "Microsoft Corp"), Is.True);
        Assert.That(app.EditCell(grid, msft, "Type", "MutualFund"), Is.True);
        Assert.That(app.EditCell(grid, msft, "Taxable", "No"), Is.True);
        app.Click("SaveButton");

        Security saved = this.file.Reload().Securities.FindSymbol("MSFT", false);
        Assert.That(saved.Price, Is.EqualTo(475.25m));
        Assert.That(saved.Name, Is.EqualTo("Microsoft Corp"));
        Assert.That(saved.SecurityType, Is.EqualTo(SecurityType.MutualFund));
        Assert.That(saved.Taxable, Is.EqualTo(YesNo.No));
    }

    [AvaloniaTest]
    public void SymbolsCannotHaveSpaces()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        SecuritiesView view = Open(app);
        Security msft = view.Securities.Single();
        Assert.That(app.EditCell(app.Get<DataGrid>("SecurityGrid"), msft, "Symbol", "MS FT"), Is.False);
        Assert.That(msft.Symbol, Is.EqualTo("MSFT"));
        Assert.That(app.Status, Does.Contain("spaces"));
        app.Get<DataGrid>("SecurityGrid").CancelEdit();
    }

    [AvaloniaTest]
    public void NewSecurityIsSaved()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        SecuritiesView view = Open(app);
        app.Click("NewSecurityButton");
        Security created = view.Selected!;
        Assert.That(created.Name, Is.EqualTo("New security"));
        app.Get<DataGrid>("SecurityGrid").CancelEdit();
        Assert.That(app.EditCell(app.Get<DataGrid>("SecurityGrid"), created, "Name", "Apple"), Is.True);
        Assert.That(app.EditCell(app.Get<DataGrid>("SecurityGrid"), created, "Symbol", "AAPL"), Is.True);
        app.Click("SaveButton");

        Assert.That(this.file.Reload().Securities.FindSymbol("AAPL", false)?.Name, Is.EqualTo("Apple"));
    }

    [AvaloniaTest]
    public void DeletingAnUnusedSecurityAsksFirst()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        SecuritiesView view = Open(app);
        app.Get<CheckBox>("ShowAllSecuritiesBox").IsChecked = true;
        MainWindowDriver.Settle();
        view.Selected = view.Securities.Single(s => s.Symbol == "VTI");

        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("Yes", seen);
        app.Click("DeleteSecurityButton");
        Assert.That(view.Securities.Select(s => s.Symbol).ToArray(), Is.EqualTo(new[] { "MSFT" }));
        app.Click("SaveButton");
        Assert.That(this.file.Reload().Securities.FindSymbol("VTI", false), Is.Null);
    }

    [AvaloniaTest]
    public void ASecurityInUseIsNotDeletedButCanBeShown()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        SecuritiesView view = Open(app);
        view.Selected = view.Securities.Single();

        List<string> seen = [];
        MainWindowDriver.AnswerNextDialog("Yes", seen);
        app.Click("DeleteSecurityButton");
        Assert.That(seen.Single(), Does.Contain("being used"));
        Assert.That(app.Money.Securities.FindSymbol("MSFT", false), Is.Not.Null);
        Assert.That(view.IsVisible, Is.False, "the transactions using it are shown");
        Assert.That(app.Rows.Single().InvestmentType, Is.EqualTo(InvestmentType.Buy));
    }

    [AvaloniaTest]
    public void StockSplitsAreAddedAndSaved()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        SecuritiesView view = Open(app);
        view.Selected = view.Securities.Single();
        MainWindowDriver.Settle();
        Assert.That(app.Get<Border>("StockSplitsPanel").IsVisible, Is.True);

        app.Click("AddStockSplitButton");
        DataGrid splits = app.Get<DataGrid>("StockSplitGrid");
        splits.CancelEdit();
        StockSplit split = splits.ItemsSource!.Cast<StockSplit>().Single();
        Assert.That(app.EditCell(splits, split, "Numerator", "3"), Is.True);
        app.Click("SaveButton");

        MoneyData reloaded = this.file.Reload();
        StockSplit saved = reloaded.StockSplits.GetStockSplitsForSecurity(reloaded.Securities.FindSymbol("MSFT", false)).Single();
        Assert.That(saved.Numerator, Is.EqualTo(3m));
        Assert.That(saved.Denominator, Is.EqualTo(1m));
    }
}
