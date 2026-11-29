using WinIslands.Services;

namespace WinIslands.Tests;

/// <summary>跨平台快捷键解析与天气码映射（macOS 11 与 macOS 12+ 共用 Core）。</summary>
public class PlatformWidgetTests
{
    [Theory]
    [InlineData("Ctrl+Alt+P", 35u, HotkeyModifiers.Control | HotkeyModifiers.Option)]
    [InlineData("Cmd+Shift+Space", 49u, HotkeyModifiers.Command | HotkeyModifiers.Shift)]
    [InlineData("ctrl+alt+p", 35u, HotkeyModifiers.Control | HotkeyModifiers.Option)]
    [InlineData("Ctrl+Alt+Right", 124u, HotkeyModifiers.Control | HotkeyModifiers.Option)]
    [InlineData("⌘⇧Space", 49u, HotkeyModifiers.Command | HotkeyModifiers.Shift)]
    [InlineData("⌃⌥⇧Space", 49u, HotkeyModifiers.Control | HotkeyModifiers.Option | HotkeyModifiers.Shift)]
    public void Hotkey_Parse_AcceptsKnownCombinations(string text, uint keyCode, HotkeyModifiers modifiers)
    {
        var parsed = HotkeyDefinition.Parse(text);

        Assert.NotNull(parsed);
        Assert.Equal(keyCode, parsed!.KeyCode);
        Assert.Equal(modifiers, parsed.Modifiers);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("P")]
    [InlineData("Ctrl+Alt+UnknownKey")]
    [InlineData("Ctrl+A+B")]
    public void Hotkey_Parse_RejectsInvalidDefinitions(string? text)
    {
        Assert.Null(HotkeyDefinition.Parse(text));
    }

    [Theory]
    [InlineData(0, "☀️")]
    [InlineData(3, "☁️")]
    [InlineData(61, "🌧️")]
    [InlineData(75, "🌨️")]
    [InlineData(95, "⛈️")]
    [InlineData(999, "🌡️")]
    public void WeatherGlyph_Emoji_MapsWmoCodes(int code, string expected)
    {
        Assert.Equal(expected, WeatherGlyph.Emoji(code));
    }

    [Theory]
    [InlineData(0, "晴")]
    [InlineData(2, "多云")]
    [InlineData(3, "阴")]
    [InlineData(45, "雾")]
    [InlineData(71, "雪")]
    [InlineData(999, "未知")]
    public void WeatherGlyph_Describe_UsesLocalizedText(int code, string expected)
    {
        Assert.Equal(expected, WeatherGlyph.Describe(code));
    }
}
