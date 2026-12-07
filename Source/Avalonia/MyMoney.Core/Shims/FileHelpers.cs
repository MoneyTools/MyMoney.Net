// Portable copy of WPF/MyMoney/Utilities/FileHelpers.cs with one fix: GetRelativePath uses Path.GetRelativePath.
// The WPF version trims the leading '/' from the folder but not from the file, so on macOS and Linux no segment ever
// matches and it returns the absolute path, which statements would then write into the statement index WPF reads.
// (Its ".." case also counts the file's depth rather than the folder's.) The WPF file can take the same fix, after
// which this copy goes.

using System;
using System.IO;

namespace Walkabout.Utilities
{
    public static class FileHelpers
    {
        /// <summary>
        /// The path of <paramref name="fileName"/> relative to the folder containing <paramref name="relativeTo"/>;
        /// the full path when they share no root (different drives).
        /// </summary>
        public static string GetRelativePath(string fileName, string relativeTo)
        {
            // make sure any redundant '..' segments are resolved.
            fileName = Path.GetFullPath(fileName);
            relativeTo = Path.GetFullPath(relativeTo);
            return Path.GetRelativePath(Path.GetDirectoryName(relativeTo), fileName);
        }

        public static bool FilesIdentical(string file1, string file2)
        {
            var info1 = new FileInfo(file1);
            var info2 = new FileInfo(file2);
            if (info1.Length != info2.Length)
            {
                return false;
            }
            var a = File.ReadAllBytes(file1);
            var b = File.ReadAllBytes(file2);
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }
            return true;
        }
    }
}
