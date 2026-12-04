using System.Windows;
using Microsoft.Win32;

namespace WinIslands.UI;

/// <summary>
/// Reads the Windows preferences that decide whether a translucent surface is allowed.
/// Mirrors how Glisse folds "reduced transparency" and "increased contrast" into the
/// glass material itself instead of leaving it to each call site.
/// </summary>
internal static class GlassPreferences
{
    private const string PersonalizeKey =
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static readonly object Sync = new();
    private static bool _loaded;
    private static bool _transparencyEnabled = true;

    /// <summary>
    /// True when the surface must fall back to a solid panel: high contrast is active,
    /// or the user turned "Transparency effects" off in Windows settings.
    /// </summary>
    internal static bool ReducedTransparency =>
        SystemParameters.HighContrast || !TransparencyEnabled;

    internal static void Invalidate()
    {
        lock (Sync)
            _loaded = false;
    }

    private static bool TransparencyEnabled
    {
        get
        {
            lock (Sync)
            {
                if (!_loaded)
                {
                    _transparencyEnabled = ReadTransparency();
                    _loaded = true;
                }

                return _transparencyEnabled;
            }
        }
    }

    private static bool ReadTransparency()
    {
        try
        {
            var value = Registry.GetValue(PersonalizeKey, "EnableTransparency", 1);
            return value switch
            {
                int i => i != 0,
                string s when int.TryParse(s, out var parsed) => parsed != 0,
                _ => true,
            };
        }
        catch
        {
            // Unreadable policy keys should not disable the intended look.
            return true;
        }
    }
}