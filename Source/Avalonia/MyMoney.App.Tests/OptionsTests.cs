using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using MyMoney.App.Dialogs;
using Walkabout.Configuration;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>View > Options…, Toggle Theme, and the settings they put into effect.</summary>
public class OptionsTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile(m =>
    {
        Currency cad = new Currency { Symbol = "CAD", Name = "Canadian Dollar", CultureCode = "en-CA", Ratio = 1.4m };
        m.Currencies.AddCurrency(cad);
    });

    [TearDown]
    public void Restore()
    {
        this.file.Dispose();
        Settings.TheSettings = null; // tests run without this computer's settings
        Sounds.Player = _ => { };
        Themes.Apply(Themes.System);
    }

    /// <summary>Settings that are never written to disk.</summary>
    private static Settings TestSettings() => new Settings(false) { Theme = Themes.Light, TransferSearchDays = 5 };

    private static string SettingsFile(string path) => path + ".settings";

    [AvaloniaTest]
    public void TheFileOptionsAreSavedNextToItAndPutIntoEffect()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Assert.That(app.Get<Control>("RentalsSection").IsVisible, Is.False);
        // WPF shows currencies unless the file's settings say otherwise
        Assert.That(app.Window.FindControl<MyMoney.App.Selectors.AccountsSelector>("Accounts")!.ShowCurrency, Is.True);
        Image flag = app.Accounts.GetVisualDescendants().OfType<Image>().First();
        Assert.That(flag.IsEffectivelyVisible && flag.Source != null, Is.True, "the flag of the display currency");

        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: w =>
        {
            Assert.That(w.FindControl<Control>("AppSection")!.IsEnabled, Is.False, "no settings for this computer in tests");
            Assert.That(w.FindControl<ComboBox>("CurrencyCombo")!.Items.Cast<string>(), Is.EquivalentTo(new[] { "USD", "CAD" }));
            w.FindControl<ComboBox>("FiscalYearCombo")!.SelectedIndex = 3;
            w.FindControl<ComboBox>("CurrencyCombo")!.SelectedItem = "CAD";
            Assert.That(w.FindControl<TextBlock>("CurrencyInfoText")!.Text, Does.StartWith("Canadian Dollar"));
            Assert.That(w.FindControl<CheckBox>("ShowCurrencyCheckBox")!.IsChecked, Is.True);
            w.FindControl<CheckBox>("ShowCurrencyCheckBox")!.IsChecked = false;
            w.FindControl<CheckBox>("RentalCheckBox")!.IsChecked = true;
        });
        app.ClickMenu("MenuViewOptions");
        MainWindowDriver.WaitUntil(() => Modal.OpenDialogs.Count == 0);
        MainWindowDriver.Settle();

        Assert.That(app.Get<Control>("RentalsSection").IsVisible, Is.True);
        Assert.That(app.Window.FindControl<MyMoney.App.Selectors.AccountsSelector>("Accounts")!.ShowCurrency, Is.False);
        Assert.That(app.Accounts.GetVisualDescendants().OfType<Image>().Any(i => i.IsEffectivelyVisible), Is.False);
        Assert.That(app.Money.Currencies.DefaultCurrency?.Symbol, Is.EqualTo("CAD"));

        Assert.That(File.Exists(SettingsFile(this.file.Path)), Is.True);
        string saved = File.ReadAllText(SettingsFile(this.file.Path));
        Assert.That(saved, Does.Contain("CAD"));
        Assert.That(saved, Does.Contain("<FiscalYearStart>3</FiscalYearStart>"));

        // and they are in effect when the file is opened again
        MainWindowDriver again = new MainWindowDriver(this.file.Path);
        Assert.That(again.Get<Control>("RentalsSection").IsVisible, Is.True);
        Assert.That(again.Window.FindControl<MyMoney.App.Selectors.AccountsSelector>("Accounts")!.ShowCurrency, Is.False);
        Assert.That(again.Money.Currencies.DefaultCurrency?.Symbol, Is.EqualTo("CAD"));
    }

    [AvaloniaTest]
    public void CancelChangesNothing()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        MainWindowDriver.AnswerNextDialog("_Cancel", beforeAnswer: w => w.FindControl<CheckBox>("RentalCheckBox")!.IsChecked = true);
        app.ClickMenu("MenuViewOptions");
        MainWindowDriver.WaitUntil(() => Modal.OpenDialogs.Count == 0);
        Assert.That(app.Get<Control>("RentalsSection").IsVisible, Is.False);
        Assert.That(File.Exists(SettingsFile(this.file.Path)), Is.False);
    }

    [AvaloniaTest]
    public void TheComputerOptionsChangeTheThemeAndAreCheckedFirst()
    {
        Settings settings = TestSettings();
        Settings.TheSettings = settings;
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Themes.Apply(settings.Theme);
        Assert.That(Application.Current!.ActualThemeVariant, Is.EqualTo(ThemeVariant.Light));

        List<string> errors = [];
        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: w =>
        {
            Assert.That(w.FindControl<ComboBox>("ThemeCombo")!.SelectedItem, Is.EqualTo(Themes.Light));
            w.FindControl<ComboBox>("ThemeCombo")!.SelectedItem = Themes.Dark;
            w.FindControl<TextBox>("TransferDaysBox")!.Text = "0";
            w.FindControl<CheckBox>("AcceptReconciledCheckBox")!.IsChecked = true;
        });
        app.ClickMenu("MenuViewOptions");
        // zero days is refused, and the dialog stays open
        MainWindowDriver.WaitUntil(() => Modal.OpenDialogs.OfType<OptionsDialog>().Any(d => d.FindControl<TextBlock>("OptionsErrorText")!.IsVisible));
        Assert.That(settings.Theme, Is.EqualTo(Themes.Light));

        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: w => w.FindControl<TextBox>("TransferDaysBox")!.Text = "7");
        MainWindowDriver.WaitUntil(() => Modal.OpenDialogs.Count == 0);
        Assert.That(settings.Theme, Is.EqualTo(Themes.Dark));
        Assert.That(settings.TransferSearchDays, Is.EqualTo(7));
        Assert.That(settings.AcceptReconciled, Is.True);
        Assert.That(Application.Current.ActualThemeVariant, Is.EqualTo(ThemeVariant.Dark));
    }

    [AvaloniaTest]
    public void ToggleThemeSwitchesBetweenLightAndDarkAndRemembersIt()
    {
        Settings settings = TestSettings();
        Settings.TheSettings = settings;
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        Themes.Apply(settings.Theme);

        app.ClickMenu("MenuViewToggleTheme");
        Assert.That(Application.Current!.ActualThemeVariant, Is.EqualTo(ThemeVariant.Dark));
        Assert.That(settings.Theme, Is.EqualTo(Themes.Dark));
        // a themed brush follows
        Assert.That(Application.Current.TryGetResource("ErrorMessageBrush", ThemeVariant.Dark, out object? dark), Is.True);
        Assert.That(app.Window.TryFindResource("ErrorMessageBrush", app.Window.ActualThemeVariant, out object? now) && now == dark, Is.True);

        app.ClickMenu("MenuViewToggleTheme");
        Assert.That(Application.Current.ActualThemeVariant, Is.EqualTo(ThemeVariant.Light));
        Assert.That(settings.Theme, Is.EqualTo(Themes.Light));
    }

    [AvaloniaTest]
    public void OptionsWorkWithNoFileOpen()
    {
        Settings.TheSettings = TestSettings();
        MainWindow window = new MainWindow();
        window.Show();
        MainWindowDriver.Settle();
        Assert.That(window.FindControl<MenuItem>("MenuViewSecurities")!.IsEnabled, Is.False);
        MainWindowDriver.AnswerNextDialog("_OK", beforeAnswer: w =>
        {
            Assert.That(w.FindControl<Control>("FileSection")!.IsEnabled, Is.False);
            Assert.That(w.FindControl<Control>("NoFileText")!.IsVisible, Is.True);
        });
        window.FindControl<MenuItem>("MenuViewOptions")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        MainWindowDriver.WaitUntil(() => Modal.OpenDialogs.Count == 0);
        window.Close();
    }

    [AvaloniaTest]
    public void SavingPlaysTheSoundWhenSoundsAreOn()
    {
        List<string> played = [];
        Sounds.Player = played.Add;
        Settings settings = TestSettings();
        settings.PlaySounds = true;
        Settings.TheSettings = settings;
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Assert.That(app.EditCell(app.Rows.First(r => r.Payee?.Name == "Market"), "Memo", "milk"), Is.True);
        app.Click("SaveButton");
        MainWindowDriver.Settle();
        Assert.That(played, Is.EqualTo(new[] { Sounds.Ding }));

        settings.PlaySounds = false;
        Assert.That(app.EditCell(app.Rows.First(r => r.Payee?.Name == "Market"), "Memo", "bread"), Is.True);
        app.Click("SaveButton");
        MainWindowDriver.Settle();
        Assert.That(played, Has.Count.EqualTo(1));
    }

    [AvaloniaTest]
    public void RowsAndBalancesUseTheThemeClasses()
    {
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        app.SelectAccount("Checking");
        Transaction market = app.Rows.First(r => r.Payee?.Name == "Market");
        market.Unaccepted = true;
        MainWindowDriver.Settle();
        DataGridRow row = app.Grid.GetVisualDescendants().OfType<DataGridRow>().Single(r => r.DataContext == market);
        Assert.That(row.Classes.Contains("unaccepted"), Is.True);
        Assert.That(row.FontWeight, Is.EqualTo(Avalonia.Media.FontWeight.Bold));
        market.Unaccepted = false;
        MainWindowDriver.Settle();
        Assert.That(row.Classes.Contains("unaccepted"), Is.False);

        // a balance below zero is in the negative brush
        Account card = app.Account("Credit Card");
        Transaction charge = app.Money.Transactions.NewTransaction(card);
        charge.Date = new DateTime(2026, 11, 25);
        charge.Amount = -1000m;
        app.Money.Transactions.AddTransaction(charge);
        _ = app.Money.Rebalance(card);
        MainWindowDriver.WaitUntil(() => card.Balance < 0);
        MainWindowDriver.Settle();
        TextBlock balance = app.Accounts.GetVisualDescendants().OfType<ListBoxItem>()
            .Single(i => i.DataContext == app.Account("Credit Card"))
            .GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("negative"));
        Assert.That(balance.Text, Does.Contain("545.25"));
        Assert.That(app.Window.TryFindResource("NegativeCurrencyForegroundBrush", app.Window.ActualThemeVariant, out object? brush) && balance.Foreground == brush, Is.True);
    }
}
