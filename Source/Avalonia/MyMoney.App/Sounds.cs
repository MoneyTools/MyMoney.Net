using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Walkabout.Utilities;

namespace MyMoney.App;

/// <summary>
/// The sound WPF plays after a save ("Play sounds" in the options), WPF's Ding.wav. Avalonia has no audio, so it is
/// played with the system's player: afplay on macOS, paplay or aplay on Linux, PowerShell's SoundPlayer on
/// Windows. Failing to play is silent.
/// </summary>
public static class Sounds
{
    /// <summary>Plays a sound by resource name; tests replace it to see what would play.</summary>
    public static Action<string> Player { get; set; } = PlayWithSystemPlayer;

    /// <summary>The sound played after a save.</summary>
    public const string Ding = "MyMoney.Ding.wav";

    /// <summary>Plays <paramref name="sound"/>, in the background.</summary>
    public static void Play(string sound) => Player(sound);

    private static void PlayWithSystemPlayer(string sound)
    {
        Task.Run(() =>
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "MyMoney-" + sound);
                if (!File.Exists(path))
                {
                    using Stream? stream = typeof(Sounds).Assembly.GetManifestResourceStream(sound);
                    if (stream == null)
                    {
                        return;
                    }
                    using FileStream file = File.Create(path);
                    stream.CopyTo(file);
                }
                foreach ((string player, string args) in Players(path))
                {
                    try
                    {
                        using Process? p = Process.Start(new ProcessStartInfo(player, args) { UseShellExecute = false, CreateNoWindow = true });
                        p?.WaitForExit(5000);
                        if (p?.ExitCode == 0)
                        {
                            return;
                        }
                    }
                    catch (Exception)
                    {
                        // not installed: try the next one
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Instance?.Error("Error playing sound", ex);
            }
        });
    }

    private static (string, string)[] Players(string path)
    {
        if (OperatingSystem.IsMacOS())
        {
            return [("afplay", $"\"{path}\"")];
        }
        if (OperatingSystem.IsWindows())
        {
            return [("powershell", $"-NoProfile -Command \"(New-Object Media.SoundPlayer '{path}').PlaySync()\"")];
        }
        return [("paplay", $"\"{path}\""), ("aplay", $"-q \"{path}\"")];
    }
}
