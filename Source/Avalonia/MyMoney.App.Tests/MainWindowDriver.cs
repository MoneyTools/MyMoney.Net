using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Walkabout.Data;

namespace MyMoney.App.Tests;

/// <summary>Drives a <see cref="MainWindow"/> the way a user would: selecting accounts, typing into cells, clicking buttons.</summary>
public sealed class MainWindowDriver
{
    /// <summary>Opens <paramref name="path"/> in a new main window and waits until its accounts are listed.</summary>
    public MainWindowDriver(string path)
    {
        this.Window = new MainWindow(path);
        this.Window.Show();
        WaitUntil(() => this.Accounts.ItemCount > 0);
        Assert.That(this.Accounts.ItemCount, Is.GreaterThan(0), $"file did not open: {this.Status}");
    }

    /// <summary>The window under test.</summary>
    public MainWindow Window { get; }

    /// <summary>The open file's data.</summary>
    public Walkabout.Data.MyMoney Money => this.Get<MyMoney.App.Views.TransactionsView>("Transactions").Money!;

    /// <summary>Shows <paramref name="report"/> in the report pane, waits until it is generated, and returns the pane.</summary>
    public MyMoney.App.Views.ReportView ShowReport(MyMoney.App.Reports.Report report)
    {
        _ = this.Window.ShowReportAsync(report);
        MyMoney.App.Views.ReportView pane = this.Get<MyMoney.App.Views.ReportView>("ReportPane");
        WaitUntil(() => pane.Writer != null && pane.Generating.IsCompleted);
        Settle();
        Assert.That(this.Get<TextBlock>("ErrorText").Text, Is.Empty.Or.Null, "the report failed");
        return pane;
    }

    /// <summary>The text of every text block in <paramref name="view"/> (a report: headings, cells...), in order.</summary>
    public static string[] Texts(Control view)
        => view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).ToArray();

    /// <summary>The account list.</summary>
    public ListBox Accounts => this.Get<ListBox>("AccountList");

    /// <summary>The transaction grid.</summary>
    public DataGrid Grid => this.Get<DataGrid>("TransactionGrid");

    /// <summary>The status bar text.</summary>
    public string? Status => this.Get<TextBlock>("StatusText").Text;

    /// <summary>Headers of the grid's visible columns, in order.</summary>
    public IReadOnlyList<string> VisibleColumns => this.Grid.Columns.Where(c => c.IsVisible).Select(c => (string)c.Header!).ToList();

    /// <summary>The transactions the grid shows.</summary>
    public IReadOnlyList<Transaction> Rows => this.Grid.ItemsSource?.Cast<Transaction>().ToList() ?? [];

    /// <summary>The account named <paramref name="name"/>.</summary>
    public Account Account(string name) => this.Accounts.Items.OfType<Account>().Single(a => a.Name == name);

    /// <summary>Shows the transactions of the account named <paramref name="name"/>.</summary>
    public void SelectAccount(string name)
    {
        this.Accounts.SelectedItem = this.Account(name);
        Settle();
    }

    /// <summary>Opens the sidebar section headed <paramref name="header"/> (ACCOUNTS, CATEGORIES, PAYEES, SECURITIES).</summary>
    public void OpenSection(string header)
    {
        this.Window.GetVisualDescendants().OfType<Expander>().Single(e => (string?)e.Header == header).IsExpanded = true;
        Settle();
    }

    /// <summary>Picks the item matching <paramref name="pick"/> in the list or tree named <paramref name="name"/>.</summary>
    public void Pick<T>(string name, Func<T, bool> pick)
    {
        ItemsControl list = this.Get<ItemsControl>(name);
        object item = list.ItemsSource!.Cast<object>().OfType<T>().First(pick)!;
        switch (list)
        {
            case TreeView tree:
                tree.SelectedItem = item;
                break;
            case Avalonia.Controls.Primitives.SelectingItemsControl selecting:
                selecting.SelectedItem = item;
                break;
            default:
                throw new InvalidOperationException($"{name} does not select items");
        }
        Settle();
    }

    /// <summary>The caption above the transactions.</summary>
    public string? Caption => this.Get<TextBlock>("CaptionText").Text;

    /// <summary>Clicks the toolbar button named <paramref name="name"/> (SaveButton, NewButton, DeleteButton).</summary>
    public void Click(string name)
    {
        this.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Settle();
    }

    /// <summary>Whether the toolbar button named <paramref name="name"/> is enabled.</summary>
    public bool IsEnabled(string name) => this.Get<Button>(name).IsEnabled;

    /// <summary>
    /// Types <paramref name="text"/> into the <paramref name="column"/> cell of <paramref name="row"/> one key at a time,
    /// replacing its text, then commits the row (as pressing Enter would, so a suggestion that completes the typed text
    /// is accepted). Returns false if the grid refused to edit the cell or to commit the value.
    /// </summary>
    public bool EditCell(Transaction row, string column, string text) => this.EditCell(this.Grid, row, column, text);

    /// <summary>As <see cref="EditCell(Transaction, string, string)"/>, in the splits grid.</summary>
    public bool EditSplit(Split row, string column, string text) => this.EditCell(this.SplitGrid, row, column, text);

    /// <summary>The selected transaction's splits grid.</summary>
    public DataGrid SplitGrid => this.Get<DataGrid>("SplitGrid");

    /// <summary>The splits the splits grid shows.</summary>
    public IReadOnlyList<Split> Splits => this.SplitGrid.ItemsSource?.Cast<Split>().ToList() ?? [];

    /// <summary>Edits a cell of any grid: see <see cref="EditCell(Transaction, string, string)"/>.</summary>
    public bool EditCell(DataGrid grid, object row, string column, string text)
    {
        grid.SelectedItem = row;
        grid.CurrentColumn = grid.Columns.Single(c => (string?)c.Header == column);
        grid.ScrollIntoView(row, grid.CurrentColumn);
        Settle();
        if (!grid.BeginEdit())
        {
            return false;
        }
        Settle();
        ComboBox? choice = grid.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(b => b.IsVisible);
        TextBox? editor = grid.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.IsVisible);
        if (choice != null)
        {
            // a drop-down cell: pick the item whose text matches
            object? item = choice.Items.Cast<object?>().FirstOrDefault(i => i?.ToString() == text);
            if (item == null)
            {
                grid.CancelEdit();
                return false;
            }
            choice.SelectedItem = item;
        }
        else if (editor != null)
        {
            // type it, as a user would: select what is there, then key the text in (or delete it)
            editor.Focus();
            editor.SelectAll();
            if (text.Length == 0)
            {
                this.Window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
            }
            else
            {
                foreach (char c in text)
                {
                    this.Window.KeyTextInput(c.ToString());
                    Dispatcher.UIThread.RunJobs();
                }
            }
            Settle();
        }
        else
        {
            grid.CancelEdit();
            return false;
        }
        bool committed = grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!committed)
        {
            grid.CancelEdit();
        }
        Settle();
        return committed;
    }

    /// <summary>
    /// Starts editing the <paramref name="column"/> cell of <paramref name="row"/> and types <paramref name="text"/> one key
    /// at a time, leaving the cell in edit mode. Returns the editor's text box.
    /// </summary>
    public TextBox TypeWithoutCommitting(Transaction row, string column, string text)
    {
        DataGrid grid = this.Grid;
        grid.SelectedItem = row;
        grid.CurrentColumn = grid.Columns.Single(c => (string?)c.Header == column);
        grid.ScrollIntoView(row, grid.CurrentColumn);
        Settle();
        Assert.That(grid.BeginEdit(), Is.True, $"could not edit {column}");
        Settle();
        TextBox editor = grid.GetVisualDescendants().OfType<TextBox>().First(b => b.IsVisible);
        editor.Focus();
        editor.SelectAll();
        foreach (char c in text)
        {
            this.Window.KeyTextInput(c.ToString());
            Dispatcher.UIThread.RunJobs();
        }
        Settle();
        return editor;
    }

    /// <summary>
    /// Arranges for the next message dialog to be answered with the button labeled <paramref name="label"/>.
    /// Works for any dialog, including ones shown inside a nested message loop. A message dialog's text is added to
    /// <paramref name="seen"/>; <paramref name="beforeAnswer"/> can fill in the dialog first.
    /// </summary>
    public static void AnswerNextDialog(string label, List<string>? seen = null, Action<Window>? beforeAnswer = null)
    {
        Stopwatch waiting = Stopwatch.StartNew();
        void TryAnswer()
        {
            // the newest open dialog (any window but a main window) that has a button labeled `label`
            Window? dialog = MyMoney.App.Dialogs.Modal.OpenDialogs.LastOrDefault(w => w.IsVisible
                && w.GetVisualDescendants().OfType<Button>().Any(b => (string?)b.Content == label));
            if (dialog == null)
            {
                if (waiting.ElapsedMilliseconds > 10000)
                {
                    throw new InvalidOperationException($"No dialog appeared to answer \"{label}\". Open: "
                        + string.Join("; ", MyMoney.App.Dialogs.Modal.OpenDialogs.Select(w => $"{w.GetType().Name} visible={w.IsVisible} buttons={string.Join(",", w.GetVisualDescendants().OfType<Button>().Select(b => b.Content))}")));
                }
                // retry on a timer: a re-posted job would keep RunJobs draining forever
                DispatcherTimer.RunOnce(TryAnswer, TimeSpan.FromMilliseconds(20));
                return;
            }
            if (dialog is MessageDialog message)
            {
                seen?.Add(message.FindControl<SelectableTextBlock>("MessageText")!.Text ?? string.Empty);
            }
            beforeAnswer?.Invoke(dialog);
            dialog.GetVisualDescendants().OfType<Button>().First(b => (string?)b.Content == label)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Dispatcher.UIThread.Post(TryAnswer, DispatcherPriority.Background);
    }

    /// <summary>Runs queued UI work until <paramref name="condition"/> holds; fails the test if <paramref name="timeoutMs"/> passes first.</summary>
    public static void WaitUntil(Func<bool> condition, int timeoutMs = 10000)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds >= timeoutMs)
            {
                Assert.Fail($"Timed out after {timeoutMs} ms waiting for a condition");
            }
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Runs queued UI work for a moment, so bindings, layout and background continuations catch up.</summary>
    public static void Settle(int ms = 150)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < ms)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    /// <summary>Windows opened during the test session and not closed yet.</summary>
    /// <summary>Clicks the menu item named <paramref name="name"/> (items of closed menus are not in the visual tree, so it is found by name).</summary>
    public void ClickMenu(string name)
    {
        MenuItem item = this.Window.FindControl<MenuItem>(name) ?? throw new InvalidOperationException($"No menu item named {name}");
        Assert.That(item.IsEffectivelyEnabled, Is.True, $"{name} is disabled");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Settle();
    }

    /// <summary>The control named <paramref name="name"/> anywhere in the window (views and selectors have their own name scopes).</summary>
    public T Get<T>(string name) where T : Control
        => this.Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible)
            ?? this.Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
            ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}");
}
