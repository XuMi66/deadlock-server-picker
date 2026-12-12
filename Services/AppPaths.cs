using System;
using System.IO;

namespace DeadlockServerPicker.Services;

public static class AppPaths
{
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeadlockServerPicker");

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    /// <summary>Last successfully fetched SDR table, used when the network is unusable.</summary>
    public static string CacheFile => Path.Combine(DataDirectory, "sdr-cache.json");

    public static string LogFile => Path.Combine(DataDirectory, "log.txt");

    public static bool EnsureDataDirectory()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
