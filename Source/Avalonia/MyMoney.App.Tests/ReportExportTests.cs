using Avalonia.Headless.NUnit;
using MyMoney.App.Reports;
using MyMoney.App.Views;

namespace MyMoney.App.Tests;

/// <summary>Exporting a report's tables as CSV.</summary>
public class ReportExportTests
{
    [AvaloniaTest]
    public void PortfolioExportsItsTablesIncludingCollapsedRows()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        ReportView pane = app.ShowReport(new PortfolioReport(app.Money, new Walkabout.StockQuotes.StockQuoteCache(app.Money, new Walkabout.StockQuotes.DownloadLog()), app.Account("Brokerage")));
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            pane.ExportCsv(path);
            string[] lines = File.ReadAllLines(path);
            Assert.That(lines[0], Is.EqualTo("Investment Portfolio Summary for Brokerage"));
            // the summary table, nested in the outer table's first cell
            Assert.That(lines, Does.Contain(",Equities,\"$4,500.00\",$500.00"));
            Assert.That(lines, Does.Contain("Total,,\"$5,500.00\",$500.00"));
            // the purchase row, collapsed on screen, is exported too
            string bought = new DateTime(2026, 10, 2).ToShortDateString();
            Assert.That(lines.Any(l => l.StartsWith("," + bought + ",Microsoft,MSFT,10.00,450.00,\"4,500.00\"")), Is.True, string.Join("\n", lines));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaTest]
    public void CashFlowExports()
    {
        using SampleFile file = new SampleFile();
        MainWindowDriver app = new MainWindowDriver(file.Path);
        ReportView pane = app.ShowReport(new CashFlowReport(app.Money));
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            pane.ExportCsv(path);
            string text = File.ReadAllText(path);
            Assert.That(text, Does.Contain("Salary"));
            Assert.That(text, Does.Contain("Food"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
