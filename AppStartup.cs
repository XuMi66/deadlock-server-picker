using System;
using System.Linq;

namespace DeadlockServerPicker;

public static class AppStartup
{
    public static string[] Args { get; set; } = Array.Empty<string>();

    /// <summary>The elevated helper was started just to apply the saved block list.</summary>
    public static bool ApplyOnly { get; private set; }

    public static void Parse(string[] args)
    {
        Args = args;
        ApplyOnly = args.Any(argument => argument.Equals("--apply-only", StringComparison.OrdinalIgnoreCase));
    }
}
