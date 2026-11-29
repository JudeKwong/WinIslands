using System;
using System.Windows;
using System.Windows.Media;

namespace WinIslands.UI;

/// <summary>
/// Crisp, colour weather glyph drawn as vectors (no emoji font, no bitmap).
/// Apple-Weather look: golden sun, soft white cloud, blue rain, snow and bolt.
/// One element per hourly cell; OnRender is a handful of cheap shapes.
/// </summary>
public sealed class WeatherGlyph : FrameworkElement
{
    public static readonly DependencyProperty CodeProperty = DependencyProperty.Register(
        nameof(Code), typeof(int), typeof(WeatherGlyph),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Code
    {
        get => (int)GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    private static Brush Frozen(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly Brush Sun = Frozen(0xFF, 0xD6, 0x0A);
    private static readonly Brush Cloud = Frozen(0xF4, 0xF8, 0xFF);
    private static readonly Brush CloudShade = Frozen(0xC7, 0xD4, 0xE8);
    private static readonly Brush Rain = Frozen(0x74, 0xCE, 0xFF);
    private static readonly Brush Snow = Frozen(0xEC, 0xF7, 0xFF);
    private static readonly Brush Bolt = Frozen(0xFF, 0xD6, 0x0A);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var size = Math.Min(w, h);
        dc.PushTransform(new TranslateTransform((w - size) / 2, (h - size) / 2));
        dc.PushTransform(new ScaleTransform(size, size));

        var code = Code;
        if (code is 0 or 1)
            DrawSun(dc, 0.5, 0.48, 0.17);
        else if (code == 2)
        {
            DrawSun(dc, 0.62, 0.34, 0.12);
            DrawCloud(dc, Cloud, 0.42, 0.86);
        }
        else if (code is 45 or 48)
        {
            DrawCloud(dc, Cloud, 0.30, 0.90);
            DrawFog(dc);
        }
        else if (code is >= 71 and <= 77 or 85 or 86)
        {
            DrawCloud(dc, Cloud, 0.30, 0.92);
            DrawSnow(dc);
        }
        else if (code is >= 95 and <= 99)
        {
            DrawCloud(dc, CloudShade, 0.30, 0.94);
            DrawBolt(dc);
        }
        else if (code is >= 51 and <= 67 or >= 80 and <= 82)
        {
            DrawCloud(dc, Cloud, 0.30, 0.92);
            DrawRain(dc, code is >= 63 and <= 67 or 81 or 82 ? 3 : 2);
        }
        else
            DrawCloud(dc, Cloud, 0.30, 0.92);

        dc.Pop();
        dc.Pop();
    }

    private static Pen RoundPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static void DrawSun(DrawingContext dc, double cx, double cy, double r)
    {
        var rayPen = RoundPen(Sun, 0.045);
        for (var i = 0; i < 8; i++)
        {
            var a = i * Math.PI / 4;
            var cos = Math.Cos(a);
            var sin = Math.Sin(a);
            dc.DrawLine(rayPen,
                new Point(cx + cos * (r + 0.055), cy + sin * (r + 0.055)),
                new Point(cx + cos * (r + 0.115), cy + sin * (r + 0.115)));
        }
        dc.DrawEllipse(Sun, null, new Point(cx, cy), r, r);
    }

    /// <summary>Puffy cloud: rounded body plus three overlapping lobes, bottom-anchored at yBase.</summary>
    private static void DrawCloud(DrawingContext dc, Brush brush, double yTop, double yBase)
    {
        var unit = yBase - yTop;
        dc.DrawRoundedRectangle(brush, null,
            new Rect(0.20, yBase - unit * 0.52, 0.62, unit * 0.52), unit * 0.26, unit * 0.26);
        dc.DrawEllipse(brush, null, new Point(0.34, yBase - unit * 0.50), unit * 0.30, unit * 0.30);
        dc.DrawEllipse(brush, null, new Point(0.53, yBase - unit * 0.66), unit * 0.34, unit * 0.34);
        dc.DrawEllipse(brush, null, new Point(0.72, yBase - unit * 0.48), unit * 0.25, unit * 0.25);
    }

    private static void DrawRain(DrawingContext dc, int drops)
    {
        var pen = RoundPen(Rain, 0.05);
        for (var i = 0; i < drops; i++)
        {
            var x = 0.36 + i * 0.14;
            dc.DrawLine(pen, new Point(x, 0.84), new Point(x - 0.035, 0.97));
        }
    }

    private static void DrawSnow(DrawingContext dc)
    {
        var pen = RoundPen(Snow, 0.028);
        for (var i = 0; i < 3; i++)
        {
            var x = 0.36 + i * 0.14;
            var y = 0.91;
            dc.DrawLine(pen, new Point(x - 0.045, y), new Point(x + 0.045, y));
            dc.DrawLine(pen, new Point(x, y - 0.045), new Point(x, y + 0.045));
            dc.DrawLine(pen, new Point(x - 0.032, y - 0.032), new Point(x + 0.032, y + 0.032));
            dc.DrawLine(pen, new Point(x - 0.032, y + 0.032), new Point(x + 0.032, y - 0.032));
        }
    }

    private static void DrawFog(DrawingContext dc)
    {
        var pen = RoundPen(CloudShade, 0.045);
        dc.DrawLine(pen, new Point(0.24, 0.85), new Point(0.62, 0.85));
        dc.DrawLine(pen, new Point(0.36, 0.95), new Point(0.76, 0.95));
    }

    private static void DrawBolt(DrawingContext dc)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(0.54, 0.76), true, true);
            ctx.LineTo(new Point(0.40, 0.94), true, false);
            ctx.LineTo(new Point(0.49, 0.94), true, false);
            ctx.LineTo(new Point(0.44, 1.05), true, false);
            ctx.LineTo(new Point(0.62, 0.86), true, false);
            ctx.LineTo(new Point(0.52, 0.86), true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(Bolt, null, geometry);
    }
}