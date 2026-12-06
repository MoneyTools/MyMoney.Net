# MyMoney on Avalonia (experimental)

An attempt to run MyMoney on macOS and Linux (and Windows) with [Avalonia UI](https://avaloniaui.net/), an open-source (MIT) cross-platform .NET UI framework.

## Status

- **MyMoney.Core** builds for plain `net10.0` on macOS, with no errors.
  It compiles the data model, SQLite/SQL Server storage, OFX, importers, stock quotes and taxes **from the WPF sources, unchanged**: the files are linked from `../WPF/MyMoney`, so the WPF app is not affected.
- **MyMoney.App** (Avalonia) opens a `.mmdb` file, lists the accounts with their balances, and shows the selected account's transactions.
  Checked on macOS (Apple silicon) with a sample file: 8 accounts, 3,616 transactions, and balances that match the running totals.
- Opening a file is **not** read-only: like the WPF app, `SqliteDatabase.Create()` adds any columns missing from older files. Data is never changed. Upgrades that need confirmation are refused, and nothing is ever saved.

## Layout

| Project | What it is |
|---|---|
| `MyMoney.Core/` | Cross-platform build of the shared core. `Shims/` holds portable stand-ins for the few WPF types the core uses. |
| `MyMoney.App/` | The Avalonia desktop app. |

Build and run:

```sh
dotnet build MyMoney.Avalonia.slnx
dotnet run --project MyMoney.App -- path/to/file.mmdb
```

## How the core is shared

The core sources still mention a few WPF types: `MessageBoxEx` prompts, `UiDispatcher`, `OutputPane`, `Point`/`Size` in settings, plus some `using System.Windows…` lines they don't need.
Rather than editing the WPF sources (they can't be built and tested on macOS), `MyMoney.Core/Shims/` supplies portable versions with the same names:

- `UiDispatcher` runs work on the thread whose `SynchronizationContext` the app sets at startup.
- `MessageBoxEx.Handler` lets the app show the core's questions. With no handler, the message is logged and the safe answer (OK, No or Cancel) is returned.
- `OutputPane` raises events the app can show (stock quote and exchange rate errors).
- Placeholder namespaces satisfy `using` lines that aren't needed.

Some files are left out because they are user-interface glue: `CsvImporter`, `CsvImportController`, `QifImporter`, `XmlImporter`, `Exporters`, `OfxDownloadController`, `SampleDatabase` and `MoneyDataObject` (see `MyMoney.Core.csproj`).

The shims are temporary. The clean fix is to move those UI calls out of the core behind small interfaces, and drop the unused `using` lines, in the WPF sources, verified by a Windows build. Then WPF and Avalonia both build the same core project.

## Next steps

1. Run the existing `UnitTests` against `MyMoney.Core` on macOS and Linux.
2. An Avalonia message box for `MessageBoxEx.Handler`; editing and saving transactions.
3. Port the views one at a time, starting with the transactions view (the largest), then categories, payees, securities, reports and charts.
4. Bring the left-out importers back once their dialogs exist in Avalonia.
5. Publish signed macOS (`osx-arm64`, `osx-x64`) and Linux builds.
