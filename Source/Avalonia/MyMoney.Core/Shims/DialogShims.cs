// Portable stand-ins for the WPF dialogs the CSV importer opens. Each one hands the question to a handler the host
// app sets (as MessageBoxEx does) and returns the answer right away, as the importer expects. With no handler the
// answer is "cancel", so nothing is imported silently.

#pragma warning disable IDE0130 // namespaces intentionally mirror the WPF ones

namespace System.Windows
{
    /// <summary>Stand-in for the WPF application: the CSV importer sets its dialog's owner to the main window.</summary>
    public class Application
    {
        /// <summary>The running application.</summary>
        public static Application Current { get; } = new Application();

        /// <summary>The main window (always null here: the host app picks the owner itself).</summary>
        public object MainWindow { get; set; }
    }
}

namespace Walkabout.Dialogs
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Walkabout.Data;
    using Walkabout.Importers;

    /// <summary>Stand-in for WPF's AccountHelper: asks the host app which account to import into.</summary>
    public static class AccountHelper
    {
        /// <summary>
        /// Asks for an account: the money, the unknown account found in the file (or null) and a prompt; returns the
        /// account, or null when cancelled. Set by the host app.
        /// </summary>
        public static Func<MyMoney, Account, string, Account> Handler { get; set; }

        /// <summary>Same signature as the WPF method.</summary>
        public static Account PickAccount(MyMoney money, Account accountTemplate, string prompt) =>
            Handler?.Invoke(money, accountTemplate, prompt);
    }

    /// <summary>What the CSV column-mapping dialog is asked.</summary>
    /// <param name="Fields">The transaction fields columns can map to.</param>
    /// <param name="Headers">The file's column headers, for a new mapping; null to edit <paramref name="Map"/>.</param>
    /// <param name="Map">The mapping to edit (a copy, which the handler may change and return).</param>
    public sealed record CsvMapRequest(string[] Fields, IReadOnlyList<string> Headers, CsvMap Map);

    /// <summary>
    /// Stand-in for the WPF CSV column-mapping dialog, with the members the importer uses. <see cref="Handler"/>
    /// shows the real dialog; it returns the mapping, or null when cancelled.
    /// </summary>
    public class CsvImportDialog
    {
        private readonly string[] fields;
        private List<string> headers;
        private CsvMap map = new CsvMap();

        /// <summary>Shows the dialog for a request; set by the host app.</summary>
        public static Func<CsvMapRequest, CsvMap> Handler { get; set; }

        /// <summary>Creates the dialog for <paramref name="expectedColumns"/>.</summary>
        public CsvImportDialog(string[] expectedColumns)
        {
            this.fields = expectedColumns;
        }

        /// <summary>Ignored: the host app picks the owner.</summary>
        public object Owner { get; set; }

        /// <summary>The mapping, after OK.</summary>
        public CsvMap Mapping => this.map;

        /// <summary>Starts a new mapping for these column headers.</summary>
        internal void SetHeaders(IEnumerable<string> headers)
        {
            this.headers = headers.ToList();
            this.map.Fields = this.headers.Select(h => new CsvFieldMap { Header = h }).ToList();
        }

        /// <summary>Edits an existing mapping.</summary>
        public void SetMap(CsvMap map)
        {
            this.map = map;
        }

        /// <summary>Asks the host app; true when the user chose OK (the mapping is then in <see cref="Mapping"/>).</summary>
        public bool? ShowDialog()
        {
            // a copy, so a cancelled edit leaves the mapping as it was
            CsvMap copy = new CsvMap
            {
                Negate = this.map.Negate,
                Fields = this.map.Fields?.Select(f => new CsvFieldMap { Header = f.Header, Field = f.Field }).ToList(),
            };
            CsvMap result = Handler?.Invoke(new CsvMapRequest(this.fields, this.headers, copy));
            if (result == null)
            {
                return false;
            }
            this.map = result;
            return true;
        }
    }
}

namespace Walkabout
{
    /// <summary>Stand-in for the WPF App class: core code reaches the main window through <c>App.Current</c>.</summary>
    internal static class App
    {
        /// <summary>The running application.</summary>
        public static System.Windows.Application Current => System.Windows.Application.Current;
    }
}

namespace Microsoft.Win32
{
    using System;

    /// <summary>Stand-in for the WPF save-file dialog: hands the question to a handler the host app sets.</summary>
    public class SaveFileDialog
    {
        /// <summary>Asks for a file to save: returns the path, or null when cancelled. Set by the host app.</summary>
        public static Func<SaveFileDialog, string> Handler { get; set; }

        /// <summary>WPF filter syntax: "Description|*.ext|Description|*.ext".</summary>
        public string Filter { get; set; }

        /// <summary>The chosen path (and the suggested one on the way in).</summary>
        public string FileName { get; set; }

        /// <summary>The dialog title.</summary>
        public string Title { get; set; }

        /// <summary>Asks the host app; true when a file was chosen.</summary>
        public bool? ShowDialog(object owner = null)
        {
            string path = Handler?.Invoke(this);
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            this.FileName = path;
            return true;
        }
    }
}
