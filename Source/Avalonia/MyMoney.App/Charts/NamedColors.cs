using System.Collections.Generic;
using Avalonia.Media;

namespace MyMoney.App.Charts;

/// <summary>Colors for categories and payees (WPF's ColorAndBrushGenerator.GenerateNamedColor).</summary>
public static class NamedColors
{
    private static readonly Dictionary<string, Color> Cache = [];

    /// <summary>
    /// The color a category's color string names ("#RRGGBB"), or one made from the name. WPF made it from
    /// string.GetHashCode, which .NET now varies from run to run; this hash stays the same, so a payee keeps its color.
    /// </summary>
    public static Color Get(string name)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(name, out Color color))
            {
                if (!(name.StartsWith('#') && Color.TryParse(name, out color)))
                {
                    uint hash = 2166136261; // FNV-1a
                    foreach (char c in name)
                    {
                        hash = (hash ^ c) * 16777619;
                    }
                    color = Color.FromRgb((byte)(hash >> 16), (byte)(hash >> 8), (byte)hash);
                }
                Cache[name] = color;
            }
            return color;
        }
    }
}
