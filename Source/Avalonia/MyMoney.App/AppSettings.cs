using System;
using System.IO;
using Walkabout.Configuration;
using Walkabout.Utilities;

namespace MyMoney.App;

/// <summary>
/// The app's own settings (recent files, the last file opened, the transfer search range…), in the WPF settings
/// format and folder: <c>&lt;local app data&gt;/MyMoney/&lt;user&gt;.settings</c>. Only the desktop app loads them; tests
/// run without, so they never touch the user's settings.
/// </summary>
internal static class AppSettings
{
    /// <summary>The settings in use, or null (tests).</summary>
    public static Settings? Current => Settings.TheSettings;

    /// <summary>Loads the settings file (or WPF's defaults when there is none) and makes it the core's.</summary>
    public static void Load()
    {
        if (Settings.TheSettings != null)
        {
            return;
        }
        Settings s = new Settings(true)
        {
            // WPF's defaults for a first run, but the theme follows the system (WPF reads "System" as Light)
            Theme = Themes.System,
            PlaySounds = true,
            TransferSearchDays = 5,
            ImportOFXAsUTF8 = false,
            ConfigFile = Path.Combine(ProcessHelper.AppDataPath, Environment.UserName + ".settings"),
        };
        try
        {
            if (File.Exists(s.ConfigFile))
            {
                s.Load(s.ConfigFile);
            }
        }
        catch (Exception ex)
        {
            Log.Instance?.Error("Error reading settings", ex);
        }
        Settings.TheSettings = s;
    }

    /// <summary>Writes the settings back, if they were loaded from (or are meant for) a file.</summary>
    public static void Save()
    {
        Settings? s = Settings.TheSettings;
        if (s == null || !s.Persist || string.IsNullOrEmpty(s.ConfigFile))
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(s.ConfigFile)!);
            s.Save();
        }
        catch (Exception ex)
        {
            Log.Instance?.Error("Error saving settings", ex);
        }
    }
}
