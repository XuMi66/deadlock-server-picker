using System;
using System.Collections.Generic;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace DeadlockServerPicker.Services;

public static class FlagService
{
    private static readonly (string Hint, string File)[] Map =
    {
        ("Argentina", "Flag_Argentina.png"), ("Australia", "Flag_Australia.png"), ("Austria", "Flag_Austria.png"),
        ("Brazil", "Flag_Brazil.png"), ("Chile", "Flag_Chile.png"), ("China", "Flag_China.png"),
        ("Hong Kong", "Flag_HongKong.png"), ("England", "Flag_England.png"), ("France", "Flag_France.png"),
        ("Germany", "Flag_Germany.png"), ("Finland", "Flag_Finland.png"), ("India", "Flag_India.png"),
        ("Japan", "Flag_Japan.png"), ("Netherlands", "Flag_Netherlands.png"), ("Peru", "Flag_Peru.png"),
        ("Poland", "Flag_Poland.png"), ("Singapore", "Flag_Singapore.png"), ("South Africa", "Flag_SouthAfrica.png"),
        ("South Korea", "Flag_SouthKorea.png"), ("Spain", "Flag_Spain.png"), ("Sweden", "Flag_Sweden.png"),
        ("United Arab Emirates", "Flag_UAE.png"),
        // Steam's US pops are named after their datacenter; only a few carry the word "USA".
        ("Atlanta", "Flag_USA.png"), ("Chicago", "Flag_USA.png"), ("Dallas", "Flag_USA.png"),
        ("Los Angeles", "Flag_USA.png"), ("Seattle", "Flag_USA.png"), ("Washington", "Flag_USA.png"),
        ("Sterling", "Flag_USA.png"), ("Wenatchee", "Flag_USA.png"), ("Guam", "Flag_USA.png"),
    };

    public static Bitmap? GetFlag(string description)
    {
        foreach (var (hint, file) in Map)
        {
            if (description.Contains(hint, StringComparison.OrdinalIgnoreCase)) return Load(file);
        }

        // Guessing a country (the old code always showed the US flag) is worse than showing none.
        return null;
    }

    private static Bitmap Load(string file)
        => new(AssetLoader.Open(new Uri("avares://DeadlockServerPicker/Assets/" + file)));
}
