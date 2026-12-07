using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MyMoney.App.Reports;

namespace MyMoney.App.Views;

/// <summary>Shows a <see cref="Report"/>: its date (when it has one), expand and collapse, and the report itself.</summary>
public partial class ReportView : UserControl
{
    private readonly Stack<Action> back = new Stack<Action>();
    private ReportWriter? writer;
    private bool generating;

    public ReportView()
    {
        this.InitializeComponent();
    }

    /// <summary>The report shown.</summary>
    public Report? Report { get; private set; }

    /// <summary>The last generation's writer (its <see cref="ReportWriter.Lines"/> are handy for tests).</summary>
    public ReportWriter? Writer => this.writer;

    /// <summary>Completes when the current generation has.</summary>
    public Task Generating { get; private set; } = Task.CompletedTask;

    /// <summary>Shows <paramref name="report"/>, replacing the one shown.</summary>
    public Task ShowAsync(Report? report)
    {
        if (this.Report != null)
        {
            this.Report.RegenerateRequested -= this.OnRegenerateRequested;
            this.Report.DrilledDown -= this.OnDrilledDown;
        }
        this.back.Clear();
        this.Report = report;
        if (report == null)
        {
            this.ReportScroller.Content = null;
            this.OptionsHost.Content = null;
            this.writer = null;
            return Task.CompletedTask;
        }
        report.RegenerateRequested += this.OnRegenerateRequested;
        report.DrilledDown += this.OnDrilledDown;
        this.OptionsHost.Content = report.CreateOptions();
        return this.RefreshAsync();
    }

    /// <summary>Generates the report again (after the data changed, say).</summary>
    public Task RefreshAsync()
    {
        this.Generating = this.GenerateAsync();
        return this.Generating;
    }

    /// <summary>Remembers how to undo a drill down, so Back can return to it.</summary>
    public void PushBack(Action undo)
    {
        this.back.Push(undo);
        this.BackButton.IsVisible = true;
    }

    private async Task GenerateAsync()
    {
        if (this.Report is not Report report)
        {
            return;
        }
        this.generating = true;
        try
        {
            this.ReportDatePicker.IsVisible = this.DateLabel.IsVisible = report.HasReportDate;
            this.ReportDatePicker.SelectedDate = report.ReportDate.Date;
            this.ErrorText.Text = string.Empty;
            ReportWriter output = new ReportWriter();
            report.SaveState();
            await report.Generate(output);
            if (report != this.Report)
            {
                return; // replaced while generating
            }
            this.writer = output;
            this.ReportScroller.Content = output.Content;
            this.ExpandAllButton.IsVisible = this.CollapseAllButton.IsVisible = output.CanExpandCollapse;
            this.BackButton.IsVisible = this.back.Count > 0;
        }
        catch (Exception ex)
        {
            this.ErrorText.Text = "The report failed: " + ex.Message;
        }
        finally
        {
            this.generating = false;
        }
    }

    private void OnDrilledDown(object? sender, Action undo) => this.PushBack(undo);

    private void OnRegenerateRequested(object? sender, EventArgs e) => _ = this.RefreshAsync();

    private void OnDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!this.generating && this.Report != null && this.ReportDatePicker.SelectedDate is DateTime date && date.Date != this.Report.ReportDate.Date)
        {
            // today means now (live prices); another day means its close
            this.Report.ReportDate = date.Date == DateTime.Today ? DateTime.Now : date.Date;
            _ = this.RefreshAsync();
        }
    }

    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (this.back.Count > 0)
        {
            this.back.Pop()();
            _ = this.RefreshAsync();
        }
    }

    /// <summary>Writes the report shown as CSV to <paramref name="path"/>.</summary>
    public void ExportCsv(string path)
    {
        using System.IO.StreamWriter output = new System.IO.StreamWriter(path, false, System.Text.Encoding.UTF8);
        this.writer?.WriteCsv(output);
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (this.writer == null || TopLevel.GetTopLevel(this)?.StorageProvider is not Avalonia.Platform.Storage.IStorageProvider storage)
        {
            return;
        }
        Avalonia.Platform.Storage.IStorageFile? file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = "Export report",
            SuggestedFileName = (this.Report?.GetType().Name ?? "Report") + ".csv",
            DefaultExtension = "csv",
            FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType("CSV file") { Patterns = ["*.csv"] }],
        });
        if (file?.TryGetLocalPath() is string path)
        {
            try
            {
                this.ExportCsv(path);
            }
            catch (Exception ex)
            {
                this.ErrorText.Text = "Export failed: " + ex.Message;
            }
        }
    }

    private void OnExpandAllClick(object? sender, RoutedEventArgs e) => this.writer?.ExpandAll();

    private void OnCollapseAllClick(object? sender, RoutedEventArgs e) => this.writer?.CollapseAll();
}
