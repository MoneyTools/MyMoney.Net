using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;
using MyMoney.App.Reports;
using MyMoney.App.Views;

namespace MyMoney.App.Tests;

/// <summary>
/// Report options remembered between runs, in the files the WPF app keeps in Reports next to the database
/// (<c>&lt;state class&gt;.xml</c>), so both apps share them.
/// </summary>
public class ReportStateTests
{
    private SampleFile file = null!;

    [SetUp]
    public void CreateFile() => this.file = new SampleFile();

    [TearDown]
    public void DeleteFile() => this.file.Dispose();

    private string ReportsFolder => Path.Combine(Path.GetDirectoryName(this.file.Path)!, "Reports");

    private static ReportView Open(MainWindowDriver app, string menu)
    {
        ReportView pane = app.Get<ReportView>("ReportPane");
        app.ClickMenu(menu);
        MainWindowDriver.WaitUntil(() => pane.Writer != null && pane.Generating.IsCompleted);
        MainWindowDriver.Settle();
        return pane;
    }

    private static ComboBox Option(ReportView pane, string name)
        => pane.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == name);

    [AvaloniaTest]
    public void TaxReportOptionsAreRememberedInWpfsFile()
    {
        // a 2025 transaction, so 2025 is one of the years to pick
        this.file.Dispose();
        this.file = new SampleFile(m =>
        {
            Walkabout.Data.Transaction t = m.Transactions.NewTransaction(m.Accounts.FindAccount("Checking"));
            t.Date = new DateTime(2025, 6, 1);
            t.Amount = -10m;
            m.Transactions.AddTransaction(t);
        });
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        ReportView pane = Open(app, "MenuReportsTaxReport");
        Option(pane, "ReportTypePicker").SelectedItem = TaxReport.ReportTypeInvestmentsOnly;
        MainWindowDriver.WaitUntil(() => ((TaxReport)pane.Report!).InvestmentsOnly && pane.Generating.IsCompleted);
        Option(pane, "FiscalYearPicker").SelectedItem = "2025";
        MainWindowDriver.WaitUntil(() => pane.Writer!.Lines[0] == "Tax Report For Financial Year 2025" && pane.Generating.IsCompleted);

        string xml = File.ReadAllText(Path.Combine(this.ReportsFolder, "TaxReportState.xml"));
        Assert.That(xml, Does.Contain("<TaxReportState").And.Contain("<InvestmentsOnly>true</InvestmentsOnly>").And.Contain("<ReportYear>2025</ReportYear>"));

        // opened again (here, or after a restart): the same options
        ReportView again = Open(new MainWindowDriver(this.file.Path), "MenuReportsTaxReport");
        TaxReport report = (TaxReport)again.Report!;
        Assert.That(report.InvestmentsOnly, Is.True);
        Assert.That(report.StartDate, Is.EqualTo(new DateTime(2025, 1, 1)));
        Assert.That(Option(again, "ReportTypePicker").SelectedItem, Is.EqualTo(TaxReport.ReportTypeInvestmentsOnly));
        Assert.That(Option(again, "FiscalYearPicker").SelectedItem, Is.EqualTo("2025"));
    }

    [AvaloniaTest]
    public void AFileWrittenByWpfIsRead()
    {
        // as WPF's XmlSerializer writes it, with its Source element and a report date that is not restored from disk
        Directory.CreateDirectory(this.ReportsFolder);
        File.WriteAllText(Path.Combine(this.ReportsFolder, "NetworthReportState.xml"), """
            <?xml version="1.0"?>
            <NetworthReportState xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <Source>Disk</Source>
              <ReportDate>2020-05-01T00:00:00</ReportDate>
              <NormalizedCurrency>EUR</NormalizedCurrency>
            </NetworthReportState>
            """);
        File.WriteAllText(Path.Combine(this.ReportsFolder, "W2ReportState.xml"), """
            <?xml version="1.0"?>
            <W2ReportState xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <Source>Disk</Source>
              <FiscalYearStart>0</FiscalYearStart>
              <Year>2024</Year>
            </W2ReportState>
            """);
        MainWindowDriver app = new MainWindowDriver(this.file.Path);

        NetWorthReport networth = (NetWorthReport)Open(app, "MenuReportsNetWorth").Report!;
        Assert.That(networth.NormalizedCurrency, Is.EqualTo("EUR"));
        Assert.That(networth.ReportDate.Date, Is.EqualTo(DateTime.Today), "the date is not restored, as in WPF");

        W2Report w2 = (W2Report)Open(app, "MenuReportsW2Report").Report!;
        Assert.That(w2.StartDate, Is.EqualTo(new DateTime(2024, 1, 1)));
    }

    [AvaloniaTest]
    public void AFiscalYearSurvivesTheRoundTrip()
    {
        // WPF saves the start date's year, so FY 2026 (July 2025 to June 2026) is saved as 2025
        using SampleFile plain = new SampleFile();
        string folder = Path.Combine(Path.GetDirectoryName(plain.Path)!, "Reports");
        MainWindowDriver app = new MainWindowDriver(plain.Path);
        TaxReport first = new TaxReport(app.Money, fiscalYearStart: 6) { StateFolder = folder };
        first.SetYear(2026);
        first.SaveState();
        Assert.That(File.ReadAllText(Path.Combine(folder, "TaxReportState.xml")), Does.Contain("<ReportYear>2025</ReportYear>"));

        TaxReport second = new TaxReport(app.Money, fiscalYearStart: 6);
        second.LoadState(folder);
        Assert.That((second.StartDate, second.EndDate), Is.EqualTo((new DateTime(2025, 7, 1), new DateTime(2026, 7, 1))));
    }

    [AvaloniaTest]
    public void AnUnreadableFileMeansTheDefaults()
    {
        Directory.CreateDirectory(this.ReportsFolder);
        File.WriteAllText(Path.Combine(this.ReportsFolder, "AccountSummaryReportState.xml"), "not xml");
        MainWindowDriver app = new MainWindowDriver(this.file.Path);
        AccountSummaryReport report = (AccountSummaryReport)Open(app, "MenuAccountSummary").Report!;
        Assert.That(report.NormalizeCurrency, Is.Null);
        Assert.That(File.ReadAllText(Path.Combine(this.ReportsFolder, "AccountSummaryReportState.xml")), Does.Contain("<AccountSummaryReportState"), "written afresh");
    }
}
