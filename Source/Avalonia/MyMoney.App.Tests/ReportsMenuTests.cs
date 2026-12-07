using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MyMoney.App.Views;

namespace MyMoney.App.Tests;

/// <summary>Every Reports menu item shows its report without error.</summary>
public class ReportsMenuTests
{
    public static readonly string[] Items =
    [
        "MenuReportsNetWorth", "MenuReportsInvestment", "MenuReportsTaxReport", "MenuReportsW2Report", "MenuReportsCashFlow", "MenuReportsCashFlowForecast", "MenuReportsRetirementPlan",
        "MenuReportsUnaccepted", "MenuFutureBills", "MenuAccountSummary",
    ];

    [AvaloniaTest]
    public void EveryReportOpens()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        ReportView pane = app.Get<ReportView>("ReportPane");
        foreach (string item in Items)
        {
            app.ClickMenu(item);
            MainWindowDriver.WaitUntil(() => pane.Writer != null && pane.Generating.IsCompleted);
            MainWindowDriver.Settle();
            Assert.That(pane.IsVisible, Is.True, item);
            Assert.That(app.Get<TextBlock>("ErrorText").Text, Is.Empty.Or.Null, item);
            Assert.That(pane.Writer!.Lines, Is.Not.Empty, item);
        }
    }
}
