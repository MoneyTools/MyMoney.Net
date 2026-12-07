# MyMoney on Avalonia (experimental)

An attempt to run MyMoney on macOS and Linux (and Windows) with [Avalonia UI](https://avaloniaui.net/), an open-source (MIT) cross-platform .NET UI framework.

## Status

- **MyMoney.Core** builds for plain `net10.0` on macOS, with no errors.
  It compiles the data model, SQLite/SQL Server storage, OFX, importers, stock quotes and taxes **from the WPF sources, unchanged**: the files are linked from `../WPF/MyMoney`, so the WPF app is not affected. One file is a fixed copy instead (`Shims/EventHandlerCollection.cs`, see [Known issues](#known-issues)).
- **MyMoney.App** (Avalonia) opens a `.mmdb` file. The sidebar has four sections, one open at a time: Accounts (with balances, and closed accounts on request), Categories (a tree, with a filter), Payees and Securities. Picking an item shows its transactions. The category tree's context menu opens a category's properties (type, recurrence, color, tax category, description) or makes a new one, merges it into another, moves it to the top level, or deletes it (one in use is merged first, as in WPF). Dragging a category onto another moves it underneath (onto empty space: to the top level), with its subcategories and properties; hold Ctrl or Cmd to merge it instead. The payee list's renames a payee, merges it into another, or keeps the rename as an alias.
  Checked on macOS (Apple silicon) with a real file (8 accounts, 3,616 transactions): balances match the running totals, and every report generates without error.
- **Transactions**: edit Num, Date, Payee, Category, Memo, Status and Amount in the grid, add and delete transactions, and save with Save or Cmd/Ctrl+S.
  - Payee, Category and Security suggest values as you type. Payee completes the first matching payee or `Transfer to: <account>`. Category and Security match anywhere in the name, so `groc` finds `Food:Groceries`; Security offers both symbols and names.
  - Typing a category or security that doesn't exist offers to create it (name, type; symbol for a security).
  - A cell's value reaches the data only when the cell or row is committed (Enter, or moving to another row), never while typing: the core acts on every value it is given, and a payee name, for example, creates a payee. Escape leaves the data untouched. (`ExplicitCommit` does this for every grid.)
  - Edits go through the core's own setters. Typing `Transfer to: <account>` as the payee makes a transfer.
  - **Splits**: Split divides a transaction; the splits panel adds, edits and deletes splits and shows the unassigned amount.
  - Category, payee and security views edit the transactions they list; rows that stand for one part of a split are read-only there.
  - Investment accounts (Brokerage, Retirement, Education, HSA) also show Activity, Security, Units and Unit Price, and have a **Portfolio** tab: holdings by security type with a pie chart (click a slice to drill in, Back to return), purchases under each security, cash, gains, and a date to see the portfolio as of. Past prices come from the quote history the WPF app downloads into `StockQuotes/` next to the file.
  - The core's rules hold: reconciled amounts can't be changed and reconciled transactions can't be deleted.
  - The title shows "Edited" until you save. Closing the window or opening another file asks whether to save.
- **Accounts**: the account list's context menu (or a double-click) opens an account's properties: name, account number, online account id, description, type, tax status, opening balance, currency (a new one is added to the file's currencies, as in WPF), web site, reconcile warning, closed and last download date. It also adds an account or a loan, deletes an account after asking (then selects the next one), imports a CSV file into the account, and edits the account's saved CSV mapping. Not ported yet: the online account (bank downloads) and the account aliases.
- **File > Import…** brings in QIF, OFX/QFX, CSV and MyMoney XML files with the WPF importers, and merges another `.mmdb` file. A QIF file asks which account it goes into first, as in WPF; an OFX statement goes to the account with its number, and an unknown number asks for the account (or a new one, starting from the statement's), remembering the choice as an alias. Downloaded transactions are unaccepted, and importing a statement again adds nothing. Results (per file and account, with errors) appear in a download pane after OFX imports or errors; otherwise the account imported into is shown. A copy of each OFX file goes to `Logs/` next to the database, as in WPF. A CSV file with an "Account Number" column is split by account; any other asks for its account. The first CSV file of an account asks which transaction field each column goes into (and whether to negate amounts); the mapping is kept in `CsvMaps/` next to the database, shared with WPF, so later files import straight away, and rows already imported (same payee, amount and date) are not added again. Merging another `.mmdb` (after WPF's warning that both files must have started from the same state) brings that file's changes to transactions with the same id and adds its other transactions to the accounts of the same name, with their attachments; statements are not merged yet (the results say so). Unlike WPF, transactions whose values are already the same are left alone, and the core's habit of writing the payee's name into an empty memo is undone (see [Known issues](#known-issues)); merging an identical copy of a real file changes nothing.
- **Attachments and statements**: while a file is open, WPF's attachment manager runs as in WPF: attachments in `<file>.Attachments/<account>/` set the transactions' attachment flags, follow a renamed account and go with deleted transactions. A renamed account's folder in `<file>.Statements/` is renamed too. Opening a file creates neither folder (WPF does).
- **Loans**: picking a loan account shows its payments, as in WPF: principal, interest, rate and balance, from the transactions in the loan's categories plus payments added by hand. Editing the rate, principal or interest rebalances the later payments; Loan properties… edits the account and its categories. Below the payments, WPF's Payments chart: principal and interest paid each year, with their totals. Export… saves the payments as CSV, in WPF's columns (plus the account each payment came from, which WPF leaves empty). Cells whose value nothing would store are refused (WPF lets you type there and loses the value).
- **Rentals**: View > Rental Management turns on the RENTALS section (saved in the file's settings, as WPF's settings dialog does): buildings, their years and departments with income, expenses and profit; a summary with each owner's share; the payments behind each total; add, edit and delete buildings.
- **View** menu: Securities (edit name, symbol, CUSIP, type, taxable, prices; stock splits; delete unused ones), Currencies (a symbol fills in its name and culture) and Aliases (pattern, type, payee).
- **Reports** menu: Net Worth (with its history bar chart and drill downs into cash and holdings), Investment Portfolio, Income Tax, W2 and Other Tax Forms, Cash Flow, Cash Flow Forecast, Unaccepted, Future Bills, Account Summary and Retirement Plan, ported from the WPF reports with the same calculations. Charts (`Charts/`: bar, area; `Reports/PieChart`) are drawn by the app, no extra packages. `Reports/ReportWriter` builds them as Avalonia controls, following the WPF `IReportWriter` call for call; each report's options (year, interval, currency…) sit in the report's toolbar. Links in a report open the account, category, payee, security or transactions behind a number. Export… saves any report's tables as CSV (collapsed rows included); the Income Tax report also exports a TurboTax `.txf` file. Report options are remembered between runs in the files WPF keeps in `Reports/` next to the database, so the two apps share them: the Income Tax report's year and choices, the W2 report's year, the Net Worth and Account Summary currency (not their date, as in WPF), and every Retirement Plan option. The fiscal year comes from the settings file the WPF app keeps next to the database.
- **Tests**: `MyMoney.App.Tests` drives the window headless (Skia rendering, so it can also capture screenshots): edits, splits, create dialogs, the sidebar, the views, each report and the save prompts, checked against the file reloaded from disk (180 tests).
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

Some files are left out because they are user-interface glue: `Exporters`, `OfxDownloadController`, `SampleDatabase` and `MoneyDataObject` (see `MyMoney.Core.csproj`). The attachment and statement managers compile as they are, with `NativeMethods.GetValidFileName` returning the name unchanged, as the WPF method in effect does (it builds a cleaned name and returns the original), so both apps use the same folder names. The importers compile with small stand-ins: `DownloadControl` (the importers only set its results list and selected entry, which the app reads back), and in `Shims/DialogShims.cs` the CSV importer's `CsvImportDialog` and `AccountHelper`, which pass their questions to handlers the app sets, as `MessageBoxEx` does.

The shims are temporary. The clean fix is to move those UI calls out of the core behind small interfaces, and drop the unused `using` lines, in the WPF sources, verified by a Windows build. Then WPF and Avalonia both build the same core project.

## Known issues

- `FileHelpers.GetRelativePath` doesn't work with Unix paths: it always returns the absolute path. It trims the leading `/` from the folder but not from the file, so the first segments never match. It is only used by `Attachments/StatementManager.cs`, which the core doesn't compile yet. The fix belongs in the WPF source (for example `Path.GetRelativePath`), checked by a Windows build, before statements are ported.
- `Category.RemoveSubcategory` renames a deleted subcategory to its bare label, and the rename points that name in the category index at the deleted category (in WPF too: after a category is moved to the top level, `FindCategory` returns the deleted one). `CategoryEdits.Delete` repairs the index afterwards; the fix belongs in the WPF source.
- `EventHandlerCollection.RaiseEvent` walks the live list of handlers, so a handler that unsubscribes while an event is raised throws "Collection was modified". WPF's weak events never do that; Avalonia bindings do when a deleted row goes away, so saving after deleting an account failed. The core compiles a copy of the file that walks a snapshot (`Shims/EventHandlerCollection.cs`); the same one-line fix in the WPF source would let the copy go.
- `QifImporter` decides whether a QIF file's account type matches before reading the type, so merging into an account that already has transactions compares it with Checking: only Checking and investment accounts can take more QIF data (in WPF too; the error appears in the import results). Fix in the WPF source.
- `Transaction.Merge`, used by WPF's database merge, writes the payee's name into an empty memo whenever the payees are different objects, which they always are when they come from another file; it also stamps `MergeDate` and `OriginalPayee` on every transaction it sees. WPF's merge also copies an amount only along with another change, and copies attachments under the other file's transaction id. The app's merge works around all of these; the `Merge` fix belongs in the WPF source.
- `FileHelpers.GetRelativePath` (above) is why statements aren't merged here yet, nor the links between accounts' statements updated after a rename: on macOS it would write absolute paths into the statement index WPF reads.
- `Transaction.InvestmentSecurity`'s setter always reports a change, even when the security is the same (the other investment setters check first). The app never sets an unchanged value, since cells only write on commit, but the core should return early when the value is unchanged (fix in the WPF source).

## Next steps

1. Decide on the WPF Retirement Plan quirks kept for matching numbers (commented in `Reports/RetirementSimulation.cs`), and fix them in both apps.
2. Run both test projects on Linux too, and in CI.
3. Account aliases and online accounts in the account dialog; then online downloads (OFX, quotes); statements (needs the `GetRelativePath` fix).
4. Publish signed macOS (`osx-arm64`, `osx-x64`) and Linux builds.
