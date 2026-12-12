using System;
using System.IO;

namespace DeadlockServerPicker.Services;

public static class Log
{
    private static readonly object Gate = new();
    private static string _path = string.Empty;

    /// <summary>
    /// Picks the first writable directory. Falls back to LocalAppData for the case where
    /// %APPDATA% was created by an elevated run and the current user cannot append to it.
    /// </summary>
    public static void Init(string directory)
    {
        foreach (var candidate in new[] { directory, FallbackDirectory() })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            try
            {
                Directory.CreateDirectory(candidate);
                var probe = Path.Combine(candidate, "log.txt");
                using (new FileStream(probe, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { }
                _path = probe;
                return;
            }
            catch
            {
                // try the next candidate
            }
        }

        _path = string.Empty;
    }

    public static string CurrentPath => _path;

    private static string FallbackDirectory()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(local) ? string.Empty : Path.Combine(local, "DeadlockServerPicker");
    }

    public static void Info(string message) => Write("INF", message);

    public static void Error(string message, Exception? exception = null)
        => Write("ERR", exception is null ? message : message + " :: " + exception.GetType().Name + ": " + exception.Message);

    private static void Write(string level, string message)
    {
        if (string.IsNullOrEmpty(_path)) return;
        try
        {
            lock (Gate)
            {
                using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var writer = new StreamWriter(stream);
                writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + message);
            }
        }
        catch
        {
            // logging must never take the app down
        }
    }
}
