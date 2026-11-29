using System;
using System.Collections.Generic;

namespace WinIslands.Services;

/// <summary>Platform-neutral modifier set; the macOS layer maps these to Carbon masks.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Option = 4,
    Command = 8,
}

/// <summary>
/// A parsed global-hotkey definition. Key codes are macOS Carbon virtual key codes
/// (layouts: ANSI). Parsing lives in Core so both the sampler and tests agree.
/// </summary>
public sealed record HotkeyDefinition(uint KeyCode, HotkeyModifiers Modifiers)
{
    private static readonly Dictionary<string, uint> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        // Letters
        ["A"] = 0, ["S"] = 1, ["D"] = 2, ["F"] = 3, ["H"] = 4, ["G"] = 5,
        ["Z"] = 6, ["X"] = 7, ["C"] = 8, ["V"] = 9, ["B"] = 11, ["Q"] = 12,
        ["W"] = 13, ["E"] = 14, ["R"] = 15, ["Y"] = 16, ["T"] = 17,
        ["O"] = 31, ["U"] = 32, ["I"] = 34, ["P"] = 35, ["L"] = 37, ["J"] = 38,
        ["K"] = 40, ["N"] = 45, ["M"] = 46,
        // Digits
        ["1"] = 18, ["2"] = 19, ["3"] = 20, ["4"] = 21, ["5"] = 23,
        ["6"] = 22, ["7"] = 26, ["8"] = 28, ["9"] = 25, ["0"] = 29,
        // Symbols
        ["="] = 24, ["-"] = 27, ["]"] = 30, ["["] = 33, ["'"] = 39, [";"] = 41,
        ["\\"] = 42, [","] = 43, ["/"] = 44, ["."] = 47, ["`"] = 50,
        // Control keys
        ["Return"] = 36, ["Enter"] = 36, ["Tab"] = 48, ["Space"] = 49,
        ["Backspace"] = 51, ["Delete"] = 51, ["Escape"] = 53, ["Esc"] = 53,
        ["Left"] = 123, ["ArrowLeft"] = 123, ["Right"] = 124, ["ArrowRight"] = 124,
        ["Down"] = 125, ["ArrowDown"] = 125, ["Up"] = 126, ["ArrowUp"] = 126,
        // Function keys
        ["F1"] = 122, ["F2"] = 120, ["F3"] = 99, ["F4"] = 118, ["F5"] = 96,
        ["F6"] = 97, ["F7"] = 98, ["F8"] = 100, ["F9"] = 101, ["F10"] = 109,
        ["F11"] = 103, ["F12"] = 111, ["F13"] = 105, ["F14"] = 107, ["F15"] = 113,
        ["F16"] = 106, ["F17"] = 64, ["F18"] = 79, ["F19"] = 80, ["F20"] = 90,
    };

    private static readonly Dictionary<string, HotkeyModifiers> ModifierAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Shift"] = HotkeyModifiers.Shift,
        ["Ctrl"] = HotkeyModifiers.Control,
        ["Control"] = HotkeyModifiers.Control,
        ["Ctl"] = HotkeyModifiers.Control,
        ["Alt"] = HotkeyModifiers.Option,
        ["Option"] = HotkeyModifiers.Option,
        ["Opt"] = HotkeyModifiers.Option,
        ["Cmd"] = HotkeyModifiers.Command,
        ["Command"] = HotkeyModifiers.Command,
        ["Meta"] = HotkeyModifiers.Command,
        ["Super"] = HotkeyModifiers.Command,
        ["Win"] = HotkeyModifiers.Command,
    };

    /// <summary>Parse strings such as "Ctrl+Alt+P", "Cmd+Shift+Space" or "⌘⇧Space".</summary>
    public static HotkeyDefinition? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var normalized = text.Trim()
            .Replace("⌘", "Cmd+", StringComparison.Ordinal)
            .Replace("⌥", "Alt+", StringComparison.Ordinal)
            .Replace("⌃", "Ctrl+", StringComparison.Ordinal)
            .Replace("⇧", "Shift+", StringComparison.Ordinal);

        var parts = normalized.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return null;

        var modifiers = HotkeyModifiers.None;
        uint? keyCode = null;

        foreach (var part in parts)
        {
            if (ModifierAliases.TryGetValue(part, out var mod))
            {
                modifiers |= mod;
                continue;
            }

            // Only one non-modifier key is allowed.
            if (keyCode is not null) return null;
            if (!Keys.TryGetValue(part, out var code)) return null;
            keyCode = code;
        }

        if (keyCode is null || modifiers == HotkeyModifiers.None) return null;
        return new HotkeyDefinition(keyCode.Value, modifiers);
    }
}
