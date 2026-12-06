using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MyMoney.App.Views;
using Walkabout.Data;
using MoneyData = Walkabout.Data.MyMoney;

namespace MyMoney.App.Tests;

/// <summary>View > Currencies and View > Aliases.</summary>
public class CurrenciesAndAliasesTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        Payee market = m.Payees.FindPayee("Market", true);
        m.Aliases.AddAlias(new Alias { Pattern = "MARKET #123", AliasType = AliasType.None, Payee = market });
    });

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    [AvaloniaTest]
    public void NewCurrencyFillsInFromItsSymbolAndIsSaved()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.ClickMenu("MenuViewCurrencies");
        CurrenciesView view = app.Get<CurrenciesView>("CurrenciesPane");
        Assert.That(view.IsVisible, Is.True);

        app.Click("NewCurrencyButton");
        DataGrid grid = app.Get<DataGrid>("CurrencyGrid");
        grid.CancelEdit();
        Currency created = view.Currencies.Single(c => c.Name == "New currency");
        Assert.That(app.EditCell(grid, created, "Symbol", "CAD"), Is.True);
        Assert.That(created.Name, Is.EqualTo("Canadian Dollar"));
        Assert.That(created.CultureCode, Does.EndWith("-CA"));
        Assert.That(app.EditCell(grid, created, "Ratio", "0.72"), Is.True);
        app.Click("SaveButton");

        Currency saved = this.file.Reload().Currencies.FindCurrency("CAD");
        Assert.That(saved.Ratio, Is.EqualTo(0.72m));
        Assert.That(saved.Name, Is.EqualTo("Canadian Dollar"));
    }

    [AvaloniaTest]
    public void AliasesAreEditedAddedAndDeleted()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.ClickMenu("MenuViewAliases");
        AliasesView view = app.Get<AliasesView>("AliasesPane");
        DataGrid grid = app.Get<DataGrid>("AliasGrid");
        Alias existing = view.Aliases.Single();
        Assert.That(existing.Payee.Name, Is.EqualTo("Market"));

        Assert.That(app.EditCell(grid, existing, "Payee", "Broker"), Is.True);
        // only existing payees are accepted
        Assert.That(app.EditCell(grid, existing, "Payee", "Nobody"), Is.False);
        grid.CancelEdit();
        Assert.That(existing.Payee.Name, Is.EqualTo("Broker"));
        Assert.That(app.EditCell(grid, existing, "Type", "Regex"), Is.True);

        app.Click("NewAliasButton");
        grid.CancelEdit();
        Alias created = view.Aliases.Single(a => a.Pattern == "New pattern");
        Assert.That(app.EditCell(grid, created, "Pattern", "DEPOSIT.*"), Is.True);
        Assert.That(app.EditCell(grid, created, "Payee", "Deposit"), Is.True);
        app.Click("SaveButton");

        MoneyData reloaded = this.file.Reload();
        IList<Alias> aliases = reloaded.Aliases.GetAliases();
        Assert.That(aliases.Single(a => a.Pattern == "MARKET #123").Payee.Name, Is.EqualTo("Broker"));
        Assert.That(aliases.Single(a => a.Pattern == "MARKET #123").AliasType, Is.EqualTo(AliasType.Regex));
        Assert.That(aliases.Single(a => a.Pattern == "DEPOSIT.*").Payee.Name, Is.EqualTo("Deposit"));

        grid.SelectedItem = view.Aliases.Single(a => a.Pattern == "DEPOSIT.*");
        MainWindowDriver.AnswerNextDialog("Yes");
        app.Click("DeleteAliasButton");
        Assert.That(view.Aliases.Select(a => a.Pattern), Is.EqualTo(new[] { "MARKET #123" }));
        app.Click("SaveButton");
        Assert.That(this.file.Reload().Aliases.GetAliases().Select(a => a.Pattern), Is.EqualTo(new[] { "MARKET #123" }));
    }
}
