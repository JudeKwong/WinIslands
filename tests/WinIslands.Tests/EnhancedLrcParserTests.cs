using WinIslands.Services;

namespace WinIslands.Tests;

public class EnhancedLrcParserTests
{
    [Fact]
    public void Parses_Word_Timestamps_Into_Ttml()
    {
        var lrc = "[00:10.00]<00:10.00>你<00:10.40>好<00:10.90>世界\n[00:12.00]下一句";
        var (doc, ttml) = EnhancedLrcParser.Parse(lrc);

        Assert.Equal("你好世界", doc.Lines[0].Text);
        Assert.Equal(2, doc.Lines.Count);
        Assert.False(ttml.IsEmpty);

        var line = ttml.Lines[0];
        Assert.Equal(3, line.Words.Count);
        Assert.Equal("你", line.Words[0].Text);
        Assert.InRange(line.Words[0].BeginSec, 9.999, 10.001);
        Assert.InRange(line.Words[0].EndSec, 10.399, 10.401);
        Assert.Equal("世界", line.Words[2].Text);
        Assert.InRange(line.Words[2].EndSec, 11.999, 12.001);
    }

    [Fact]
    public void Keeps_Plain_Lrc_Compatible()
    {
        var (doc, ttml) = EnhancedLrcParser.Parse("[00:01.00]Hello\n[00:03.00]World");

        Assert.Equal(2, doc.Lines.Count);
        Assert.Equal("Hello", doc.Lines[0].Text);
        Assert.Equal(2, ttml.Lines.Count);
        Assert.Empty(ttml.Lines[0].Words);
        Assert.InRange(ttml.Lines[0].EndSec, 2.999, 3.001);
    }

    [Fact]
    public void Pairs_Translation_Line_With_Same_Timestamp()
    {
        var lrc = "[00:10.00]Hello\n[00:10.00]你好\n[00:12.00]World";
        var (_, ttml) = EnhancedLrcParser.Parse(lrc);

        Assert.Equal(2, ttml.Lines.Count);
        Assert.Equal("Hello", ttml.Lines[0].Text);
        Assert.Equal("你好", ttml.Lines[0].Translation);
        Assert.Equal("World", ttml.Lines[1].Text);
    }

    [Fact]
    public void Empty_Input_Returns_Empty_Documents()
    {
        var (doc, ttml) = EnhancedLrcParser.Parse("   \n  ");

        Assert.True(doc.IsEmpty);
        Assert.True(ttml.IsEmpty);
    }
}
