// Portable stand-ins for the few WPF and Windows Forms types the shared core sources mention.
// They let the core compile unchanged on macOS and Linux. Each one keeps only the members the core uses.
// Temporary: the long-term fix is to move these UI calls out of the core behind interfaces.

#pragma warning disable IDE0130 // namespaces intentionally mirror the WPF ones

namespace System.Windows
{
    /// <summary>Buttons offered by <see cref="Walkabout.Utilities.MessageBoxEx"/>.</summary>
    public enum MessageBoxButton { OK = 0, OKCancel = 1, YesNoCancel = 3, YesNo = 4 }

    /// <summary>Icon shown by <see cref="Walkabout.Utilities.MessageBoxEx"/>.</summary>
    public enum MessageBoxImage { None = 0, Error = 16, Hand = 16, Stop = 16, Question = 32, Exclamation = 48, Warning = 48, Asterisk = 64, Information = 64 }

    /// <summary>Answer returned by <see cref="Walkabout.Utilities.MessageBoxEx"/>.</summary>
    public enum MessageBoxResult { None = 0, OK = 1, Cancel = 2, Yes = 6, No = 7 }

    /// <summary>Visibility state, used by view-model properties in the core.</summary>
    public enum Visibility { Visible = 0, Hidden = 1, Collapsed = 2 }

    /// <summary>A 2D point (window position in settings, data points in math helpers).</summary>
    public struct Point
    {
        /// <summary>Creates a point at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        public Point(double x, double y) { this.X = x; this.Y = y; }

        /// <summary>Horizontal coordinate.</summary>
        public double X { get; set; }

        /// <summary>Vertical coordinate.</summary>
        public double Y { get; set; }
    }

    /// <summary>A 2D size (window and dialog sizes in settings).</summary>
    public struct Size
    {
        /// <summary>Creates a size of <paramref name="width"/> by <paramref name="height"/>.</summary>
        public Size(double width, double height) { this.Width = width; this.Height = height; }

        /// <summary>Horizontal extent.</summary>
        public double Width { get; set; }

        /// <summary>Vertical extent.</summary>
        public double Height { get; set; }
    }

    /// <summary>Marker base type: the core checks whether an event handler targets a UI object.</summary>
    public class DependencyObject { }

    /// <summary>Event data for UI events raised by shim UI objects.</summary>
    public class RoutedEventArgs : EventArgs { }

    /// <summary>Handler signature for <see cref="RoutedEventArgs"/> events.</summary>
    public delegate void RoutedEventHandler(object sender, RoutedEventArgs e);
}

namespace System.Windows.Documents
{
    using System.Collections.Generic;
    using System.Text;

    /// <summary>Collection of text runs and links inside a <see cref="Paragraph"/> or <see cref="Hyperlink"/>.</summary>
    public class InlineCollection : List<object>
    {
        /// <summary>Adds a text run.</summary>
        public void Add(string text) => base.Add(text);

        /// <summary>Returns the plain text of all runs and links.</summary>
        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            foreach (object inline in this)
            {
                sb.Append(inline);
            }
            return sb.ToString();
        }
    }

    /// <summary>A block of text the core sends to the output pane (errors from online services).</summary>
    public class Paragraph
    {
        /// <summary>The text runs and links in this paragraph.</summary>
        public InlineCollection Inlines { get; } = new InlineCollection();

        /// <summary>Returns the paragraph as plain text.</summary>
        public override string ToString() => this.Inlines.ToString();
    }

    /// <summary>A link inside a <see cref="Paragraph"/>.</summary>
    public class Hyperlink : DependencyObject
    {
        /// <summary>Where the link points.</summary>
        public Uri NavigateUri { get; set; }

        /// <summary>Mouse cursor shown over the link (ignored by the shim).</summary>
        public object Cursor { get; set; }

        /// <summary>The link text.</summary>
        public InlineCollection Inlines { get; } = new InlineCollection();

        /// <summary>Raised when the link is clicked (a host UI may raise it).</summary>
        public event RoutedEventHandler PreviewMouseLeftButtonDown;

        /// <summary>Raises <see cref="PreviewMouseLeftButtonDown"/>.</summary>
        public void RaiseClick() => this.PreviewMouseLeftButtonDown?.Invoke(this, new RoutedEventArgs());

        /// <summary>Returns the link text followed by its target.</summary>
        public override string ToString() => $"{this.Inlines} ({this.NavigateUri})";
    }
}

namespace System.Windows.Input
{
    /// <summary>Standard mouse cursors (only named, never shown, by the core).</summary>
    public static class Cursors
    {
        /// <summary>The arrow cursor.</summary>
        public static readonly object Arrow = new object();
    }
}

namespace System.Windows.Threading
{
    using System.Threading;

    /// <summary>
    /// Runs work on the UI thread, through the <see cref="SynchronizationContext"/> it was created on.
    /// The OFX download code receives one of these to report progress.
    /// </summary>
    public class Dispatcher
    {
        private readonly SynchronizationContext context;

        /// <summary>Creates a dispatcher bound to <paramref name="context"/> (null: run work inline).</summary>
        public Dispatcher(SynchronizationContext context) { this.context = context; }

        /// <summary>Creates a dispatcher bound to the calling thread's synchronization context.</summary>
        public static Dispatcher FromCurrentThread() => new Dispatcher(SynchronizationContext.Current);

        /// <summary>A dispatcher for the calling thread, as in WPF.</summary>
        public static Dispatcher CurrentDispatcher => FromCurrentThread();

        /// <summary>The synchronization context work is posted to (null: work runs inline).</summary>
        public SynchronizationContext Context => this.context;

        /// <summary>Queues <paramref name="d"/> on the UI thread without waiting.</summary>
        public object BeginInvoke(Delegate d, params object[] args)
        {
            if (this.context == null)
            {
                return d.DynamicInvoke(args);
            }
            this.context.Post(_ => d.DynamicInvoke(args), null);
            return null;
        }

        /// <summary>Runs <paramref name="d"/> on the UI thread and waits for its result.</summary>
        public object Invoke(Delegate d, params object[] args)
        {
            if (this.context == null || SynchronizationContext.Current == this.context)
            {
                return d.DynamicInvoke(args);
            }
            object result = null;
            this.context.Send(_ => result = d.DynamicInvoke(args), null);
            return result;
        }
    }
}

// Namespaces the core sources import but whose types they do not use on the code paths compiled here.
namespace System.Windows.Navigation { internal static class NamespacePlaceholder { } }
namespace System.Windows.Forms { internal static class NamespacePlaceholder { } }
namespace System.Windows.Forms.Design.Behavior { internal static class NamespacePlaceholder { } }
namespace System.Windows.Forms.VisualStyles
{
    /// <summary>Placeholder for a <c>using static</c> import in the stock quote code.</summary>
    public static class VisualStyleElement { }
}
namespace System.Windows.Ink { internal static class NamespacePlaceholder { } }
namespace System.Windows.Interop { internal static class NamespacePlaceholder { } }
namespace System.Windows.Xps.Serialization { internal static class NamespacePlaceholder { } }
namespace System.DirectoryServices { internal static class NamespacePlaceholder { } }
namespace ModernWpf.Controls { internal static class NamespacePlaceholder { } }
namespace ModernWpf.Controls.Primitives { internal static class NamespacePlaceholder { } }
namespace Walkabout.Setup
{
    /// <summary>Folder permissions for a SQL Server database, which only exists on Windows.</summary>
    public static class DirectorySetup
    {
        /// <summary>Not supported off Windows: SQL Server databases are a Windows-only option.</summary>
        public static void AddWritePermission(System.Security.Principal.IdentityReference accountId, string path)
            => throw new System.PlatformNotSupportedException("SQL Server databases are only supported on Windows.");
    }
}
namespace Walkabout.Attachments
{
    using Walkabout.Data;

    /// <summary>
    /// Stand-in for the WPF attachment manager. The XML importer names it only on a "cut" path it never takes
    /// (its action is always "copy"), so reaching it is a bug.
    /// </summary>
    public class AttachmentManager
    {
        /// <summary>Not supported in the portable core.</summary>
        public void MoveAttachments(Transaction transaction, Account newAccount) =>
            throw new System.NotSupportedException("Moving attachments is not supported here");
    }
}

namespace Walkabout.Views.Controls
{
    /// <summary>
    /// Stand-in for the WPF download panel the QIF importer reports to: it only sets the list of results, which
    /// the host app reads back from <see cref="DownloadEventTree"/>.
    /// </summary>
    public class DownloadControl
    {
        /// <summary>The results list.</summary>
        public DownloadResults DownloadEventTree { get; } = new DownloadResults();

        /// <summary>The entry the importer wants shown (the last account imported into), or null.</summary>
        public Walkabout.Importers.DownloadData SelectedEntry { get; private set; }

        /// <summary>Records the entry to show.</summary>
        public void SelectEntry(Walkabout.Importers.DownloadData entry) => this.SelectedEntry = entry;
    }

    /// <summary>Holds the results the importer reports.</summary>
    public class DownloadResults
    {
        /// <summary>The importer's results (download entries).</summary>
        public System.Collections.IEnumerable ItemsSource { get; set; }
    }
}

namespace Walkabout.Views
{
    /// <summary>Type key only: settings files store the transactions view state under this type name.</summary>
    public class TransactionsView { }
}
