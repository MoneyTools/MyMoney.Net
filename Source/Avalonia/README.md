# MyMoney on Avalonia (experimental)

An attempt to run MyMoney on macOS and Linux (and Windows) with [Avalonia UI](https://avaloniaui.net/), an open-source (MIT) cross-platform .NET UI framework.

## Status

- **MyMoney.Core** builds for plain `net10.0` on macOS, with no errors.
  It compiles the data model, SQLite/SQL Server storage, OFX, importers, stock quotes and taxes **from the WPF sources, unchanged**: the files are linked from `../WPF/MyMoney`, so the WPF app is not affected.
- **MyMoney.App** (Avalonia) opens a `.mmdb` file. The sidebar has four sections, one open at a time: Accounts (with balances, and closed accounts on request), Categories (a tree, with a filter), Payees and Securities. Picking an item shows its transactions. The category tree's context menu opens a category's properties (type, recurrence, color, tax category, description) or makes a new one; the payee list's renames a payee, merges it into another, or keeps the rename as an alias.
  Checked on macOS (Apple silicon) with a real file (8 accounts, 3,616 transactions): balances match the running totals, and every report generates without error.
- **Transactions**: edit Num, Date, Payee, Category, Memo, Status and Amount in the grid, add and delete transactions, and save with Save or Cmd/Ctrl+S.
  - Payee, Category and Security suggest values as you type. Payee completes the first matching payee or `Transfer to: <account>`. Category and Security match anywhere in the name, so `groc` finds `Food:Groceries`; Security offers both symbols and names.
  - Typing a category or security that doesn't exist offers to create it (name, type; symbol for a security).
  - A cell's value reaches the data only when the cell or row is committed (Enter, or moving to another row), never while typing: the core acts on every value it is given, and a payee name, for example, creates a payee. Escape leaves the data untouched. (`ExplicitCommit` does this for every grid.)
  - Edits go through the core's own setters. Typing `Transfer to: <account>` as the payee makes a transfer.
  - **Splits**: Split divides a transaction; the splits panel adds, edits and deletes splits and shows the unassigned amount.
  - Category, payee and security views edit the transactions they list; rows that stand for one part of a split are read-only there.
  - Investment accounts (Brokerage, Retirement, Education, HSA) also show Activity, Security, Units and Unit Price, and have a **Portfolio** tab: holdings by security type with a pie chart (click a slice to drill in, Back to return), purchases under each security, cash, gains, and a date to see the portfolio as of. Past prices come from the quote history the WPF app downloads into `StockQuotes/` next to the file.
  - The core's rules hold: reconciled amounts can't be changed and reconciled transactions can't be deleted. Loan accounts (WPF shows those in a separate loans view) stay view-only for now.
  - The title shows "Edited" until you save. Closing the window or opening another file asks whether to save.
- **View** menu: Securities (edit name, symbol, CUSIP, type, taxable, prices; stock splits; delete unused ones), Currencies (a symbol fills in its name and culture) and Aliases (pattern, type, payee).
- **Reports** menu: Net Worth (with its history bar chart and drill downs into cash and holdings), Investment Portfolio, Income Tax, W2 and Other Tax Forms, Cash Flow, Unaccepted, Future Bills and Account Summary, ported from the WPF reports with the same calculations. Charts (`Charts/`: bar, area; `Reports/PieChart`) are drawn by the app, no extra packages. `Reports/ReportWriter` builds them as Avalonia controls, following the WPF `IReportWriter` call for call; each report's options (year, interval, currency…) sit in the report's toolbar. Links in a report open the account, category, payee, security or transactions behind a number. CSV and TXF export are not there yet. The fiscal year comes from the settings file the WPF app keeps next to the database.
- **Tests**: `MyMoney.App.Tests` drives the window headless (Skia rendering, so it can also capture screenshots): edits, splits, create dialogs, the sidebar, the views, each report and the save prompts, checked against the file reloaded from disk (102 tests).
- The core's questions and errors (`MessageBoxEx`) appear in an Avalonia dialog, `MessageDialog`. It returns the answer straight away, as the core expects, from the UI thread or a background thread.
- The WPF app's `UnitTests` run against `MyMoney.Core` on macOS: 12 of 13 pass. `TestRelativeUri` is skipped off Windows, because its inputs are Windows paths (`c:\...`). See [Known issues](#known-issues).
- Opening a file is **not** read-only: like the WPF app, `SqliteDatabase.Create()` adds any columns missing from older files. Data is never changed. Upgrades that need confirmation are refused. Nothing is written until you save.

## Layout

| Project | What it is |
|---|---|
| `MyMoney.Core/` | Cross-platform build of the shared core. `Shims/` holds portable stand-ins for the few WPF types the core uses. |
| `MyMoney.App/` | The Avalonia desktop app. |
| `MyMoney.Core.Tests/` | Runs the WPF `UnitTests` (linked, unchanged) against `MyMoney.Core`. |
| `MyMoney.App.Tests/` | Drives the Avalonia main window headless (no screen needed): editing, views, reports, saving and prompts, checked against the file on disk. `Screenshots` and `RealFileSmoke` are explicit tests (see their comments). |

Build and run:

```sh
dotnet build MyMoney.Avalonia.slnx
dotnet run --project MyMoney.App -- path/to/file.mmdb
dotnet test MyMoney.Avalonia.slnx
```

## How the core is shared

The core sources still mention a few WPF types: `MessageBoxEx` prompts, `UiDispatcher`, `OutputPane`, `Point`/`Size` in settings, plus some `using System.Windows…` lines they don't need.
Rather than editing the WPF sources (they can't be built and tested on macOS), `MyMoney.Core/Shims/` supplies portable versions with the same names:

- `UiDispatcher` runs work on the thread whose `SynchronizationContext` the app sets at startup.
- `MessageBoxEx.Handler` lets the app show the core's questions. With no handler, the message is logged and the safe answer (OK, No or Cancel) is returned.
- `OutputPane` raises events the app can show (stock quote and exchange rate errors).
- Placeholder namespaces satisfy `using` lines that aren't needed.

The core also embeds the data files the WPF project embeds (OFX DTDs and provider list, `TxfSpec.txt`, sample data), under the same resource names. It copies `FederalTaxes.json` and `StateTaxes.json` to the output folder.

Some files are left out because they are user-interface glue: `CsvImporter`, `CsvImportController`, `QifImporter`, `XmlImporter`, `Exporters`, `OfxDownloadController`, `SampleDatabase` and `MoneyDataObject` (see `MyMoney.Core.csproj`).

The shims are temporary. The clean fix is to move those UI calls out of the core behind small interfaces, and drop the unused `using` lines, in the WPF sources, verified by a Windows build. Then WPF and Avalonia both build the same core project.

## Known issues

- `FileHelpers.GetRelativePath` doesn't work with Unix paths: it always returns the absolute path. It trims the leading `/` from the folder but not from the file, so the first segments never match. It is only used by `Attachments/StatementManager.cs`, which the core doesn't compile yet. The fix belongs in the WPF source (for example `Path.GetRelativePath`), checked by a Windows build, before statements are ported.
- `Transaction.InvestmentSecurity`'s setter always reports a change, even when the security is the same (the other investment setters check first). The app never sets an unchanged value, since cells only write on commit, but the core should return early when the value is unchanged (fix in the WPF source).

## Next steps

1. Cash Flow Forecast and Retirement Plan reports (on the ported charts).
2. The remaining views: loans and rentals; the category tree's drag and drop (merge, reparent).
3. Report export (CSV, TXF), and report options remembered between runs.
4. Run both test projects on Linux too, and in CI.
5. Bring the left-out importers back once their dialogs exist in Avalonia; online downloads (OFX, quotes).
6. Publish signed macOS (`osx-arm64`, `osx-x64`) and Linux builds.
