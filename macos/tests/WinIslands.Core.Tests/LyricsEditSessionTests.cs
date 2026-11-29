using System;
using System.Linq;
using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

public sealed class LyricsEditSessionTests
{
    [Fact]
    public void LoadLrc_ParsesMetadataAndTimeline()
    {
        var session = new LyricsEditSession();
        session.LoadLrc("[ti:测试歌曲]\n[ar:歌手]\n[00:01.00]第一行\n[00:04.50]第二行\n");

        Assert.Equal("测试歌曲", session.Title);
        Assert.Equal("歌手", session.Artist);
        Assert.Equal(2, session.Lines.Count);
        Assert.Equal(1.0, session.Lines[0].StartSec, 3);
        Assert.Equal(4.5, session.Lines[0].EndSec, 3);
    }

    [Fact]
    public void StampLine_MovesPreviousEndAndKeepsOrder()
    {
        var session = new LyricsEditSession();
        session.AddLine("A");
        session.AddLine("B");

        session.StampLine(0, 2.0);
        session.StampLine(1, 5.0);

        Assert.Equal(2.0, session.Lines[0].StartSec, 3);
        Assert.Equal(5.0, session.Lines[0].EndSec, 3);
        Assert.Equal(5.0, session.Lines[1].StartSec, 3);
    }

    [Fact]
    public void SplitWords_HandlesCjkAndLatin()
    {
        var session = new LyricsEditSession();
        var line = session.AddLine("你好 world!");
        line.StartSec = 1;
        line.EndSec = 3;

        session.SplitWords(line);

        Assert.Equal(new[] { "你", "好", "world", "!" }, line.Words.Select(w => w.Text).ToArray());
        Assert.Equal(1.0, line.Words[0].StartSec, 3);
        Assert.Equal(3.0, line.Words[^1].EndSec, 3);
    }

    [Fact]
    public void StampWord_SetsPreviousWordEnd()
    {
        var session = new LyricsEditSession();
        var line = session.AddLine("你好");
        line.StartSec = 1;
        line.EndSec = 4;
        session.SplitWords(line);

        session.StampWord(line, 0, 1.2);
        session.StampWord(line, 1, 1.8);

        Assert.Equal(1.2, line.Words[0].StartSec, 3);
        Assert.Equal(1.8, line.Words[0].EndSec, 3);
        Assert.Equal(1.8, line.Words[1].StartSec, 3);
    }

    [Fact]
    public void ExportLrc_ContainsEnhancedWordTags()
    {
        var session = new LyricsEditSession();
        session.Title = "T";
        var line = session.AddLine("你好");
        line.StartSec = 1.5;
        line.EndSec = 3;
        session.SplitWords(line);

        var lrc = session.ExportLrc();

        Assert.Contains("[ti:T]", lrc);
        Assert.Contains("[00:01.50]<00:01.50>你<00:02.25>好", lrc);
    }

    [Fact]
    public void ExportTtml_RoundTripsThroughParser()
    {
        var session = new LyricsEditSession();
        var line = session.AddLine("你好世界");
        line.StartSec = 1;
        line.EndSec = 5;
        session.SplitWords(line);

        var ttml = session.ExportTtml();
        var parsed = TtmlParser.Parse(ttml);

        Assert.Single(parsed.Lines);
        Assert.Equal("你好世界", parsed.Lines[0].Text);
        Assert.Equal(4, parsed.Lines[0].Words.Count);
        Assert.Equal(1.0, parsed.Lines[0].BeginSec, 3);
    }

    [Fact]
    public void LoadTtml_KeepsWordTiming()
    {
        var session = new LyricsEditSession();
        session.LoadTtml("""
<?xml version="1.0" encoding="utf-8"?>
<tt xmlns="http://www.w3.org/ns/ttml"><body><div>
<p begin="00:00:01.000" end="00:00:03.000"><span begin="00:00:01.000" end="00:00:02.000">你</span><span begin="00:00:02.000" end="00:00:03.000">好</span></p>
</div></body></tt>
""");

        Assert.Single(session.Lines);
        Assert.Equal(2, session.Lines[0].Words.Count);
        Assert.Equal(2.0, session.Lines[0].Words[1].StartSec, 3);
    }

    [Fact]
    public void RenumberEnds_FixesOverlapAndInvalidEnds()
    {
        var session = new LyricsEditSession();
        var a = session.AddLine("A");
        var b = session.AddLine("B");
        a.StartSec = 1; a.EndSec = 10;
        b.StartSec = 5; b.EndSec = 4;

        session.RenumberEnds();

        Assert.Equal(5, a.EndSec, 3);
        Assert.True(b.EndSec > b.StartSec);
    }

    [Fact]
    public void SortByTime_ReordersLines()
    {
        var session = new LyricsEditSession();
        var a = session.AddLine("A"); a.StartSec = 5;
        var b = session.AddLine("B"); b.StartSec = 2;

        session.SortByTime();

        Assert.Equal("B", session.Lines[0].Text);
    }

    [Fact]
    public void TimeFormatting_RoundTrips()
    {
        Assert.True(LyricsTime.TryParse("01:02.50", out var seconds));
        Assert.Equal(62.5, seconds, 3);
        Assert.Equal("01:02.50", LyricsTime.FormatEditable(62.5));
        Assert.Equal("00:00:01.234", LyricsTime.FormatTtml(1.234));
    }

    [Fact]
    public void LoadPlainText_AssignsSequentialTimes()
    {
        var session = new LyricsEditSession();
        session.LoadPlainText("a\n\nb\n");

        Assert.Equal(2, session.Lines.Count);
        Assert.Equal(0, session.Lines[0].StartSec);
        Assert.Equal(4, session.Lines[1].StartSec);
    }
}
