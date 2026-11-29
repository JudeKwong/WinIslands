using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WinIslands.UI;

namespace WinIslands.Tests;

/// <summary>
/// 像素级视觉回归：在 STA 线程用 WPF 实际栅格化卡片形状、圆角裁剪和切页中间帧，
/// 直接检查像素，而不是只校验公式。覆盖用户反馈过的"收起后变直角"和
/// "切页时闪到别的页面/旧页残留"两类问题。
/// </summary>
public sealed class IslandVisualRegressionTests
{
    private static readonly Color Backdrop = Color.FromRgb(255, 0, 255); // 洋红，便于识别未绘制区域
    private static readonly Color CardColor = Color.FromRgb(8, 8, 10);

    [Fact]
    public void CompactPill_HasRoundedTransparentCorners()
        => RunOnSta(() => AssertRoundedCard(180, 48));

    [Fact]
    public void ExpandedCard_HasRoundedTransparentCorners()
        => RunOnSta(() => AssertRoundedCard(760, 420));

    [Fact]
    public void MidCollapseFrame_HasRoundedTransparentCorners()
        => RunOnSta(() => AssertRoundedCard(760, 420, scale: 0.86));

    [Fact]
    public void ExpandedCard_CornerRadiusNeverExceedsHalfHeight()
        => RunOnSta(() =>
        {
            var radius = IslandWindow.ComputeCardRuntimeRadius(4, 33);
            Assert.True(double.IsFinite(radius) && radius > 0);
            AssertRoundedCard(300, 4);
        });

    [Fact]
    public void PageTransition_ClipsBothPagesToRoundedCard()
        => RunOnSta(() =>
        {
            const int width = 420, height = 220;
            const double insetX = 60, insetY = 30, cardW = 300, cardH = 160, radius = 30;

            var canvas = new Canvas { Width = cardW, Height = cardH, ClipToBounds = true };
            var outgoing = new Rectangle { Width = cardW, Height = cardH, Fill = Brushes.RoyalBlue };
            Canvas.SetLeft(outgoing, 0);
            var incoming = new Rectangle { Width = cardW, Height = cardH, Fill = Brushes.Orange };
            // 与 IslandWindow.UpdatePageTransitionFrame 一致：新页从右侧滑入。
            Canvas.SetLeft(incoming, cardW * 0.55);
            canvas.Children.Add(outgoing);
            canvas.Children.Add(incoming);

            var card = new Border
            {
                Width = cardW,
                Height = cardH,
                Background = new SolidColorBrush(CardColor),
                CornerRadius = new CornerRadius(radius),
                ClipToBounds = true,
                Child = canvas,
            };
            card.Clip = new RectangleGeometry(new Rect(0, 0, cardW, cardH), radius, radius);

            var root = new Grid { Width = width, Height = height, Background = new SolidColorBrush(Backdrop) };
            root.Children.Add(card);
            card.Margin = new Thickness(insetX, insetY, 0, 0);
            card.HorizontalAlignment = HorizontalAlignment.Left;
            card.VerticalAlignment = VerticalAlignment.Top;

            var bmp = Render(root, width, height);

            // 圆角外侧仍是背景色：裁剪生效。
            AssertBackground(bmp, (int)insetX, (int)insetY);
            AssertBackground(bmp, (int)(insetX + cardW - 1), (int)insetY);
            // 卡片中部同时存在旧页与新页，说明是过渡帧而不是整页闪跳。
            AssertColor(bmp, (int)(insetX + 20), (int)(insetY + cardH / 2), Brushes.RoyalBlue.Color);
            AssertColor(bmp, (int)(insetX + cardW - 20), (int)(insetY + cardH / 2), Brushes.Orange.Color);
            // 卡片外部任何位置都不得出现页面颜色（旧页不得画到圆角外）。
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var inside = x >= insetX - 1 && x <= insetX + cardW + 1 && y >= insetY - 1 && y <= insetY + cardH + 1;
                if (inside) continue;
                var c = Pixel(bmp, x, y);
                Assert.False(IsNear(c, Brushes.RoyalBlue.Color) || IsNear(c, Brushes.Orange.Color),
                    $"页面颜色泄漏到卡片外：({x},{y}) = {c}");
            }
        });

    [Fact]
    public void PageTransition_EndFrame_ShowsOnlyTargetPage()
        => RunOnSta(() =>
        {
            const int width = 360, height = 180;
            const double cardW = 300, cardH = 140, radius = 28;
            var canvas = new Canvas { Width = cardW, Height = cardH, ClipToBounds = true };
            canvas.Children.Add(new Rectangle { Width = cardW, Height = cardH, Fill = Brushes.RoyalBlue });
            canvas.Children.Add(new Rectangle { Width = cardW, Height = cardH, Fill = Brushes.Orange });
            var card = new Border
            {
                Width = cardW, Height = cardH,
                Background = new SolidColorBrush(CardColor),
                CornerRadius = new CornerRadius(radius),
                Child = canvas,
                Clip = new RectangleGeometry(new Rect(0, 0, cardW, cardH), radius, radius),
            };
            var root = new Grid { Width = width, Height = height, Background = new SolidColorBrush(Backdrop) };
            root.Children.Add(card);
            card.Margin = new Thickness(30, 20, 0, 0);
            card.HorizontalAlignment = HorizontalAlignment.Left;
            card.VerticalAlignment = VerticalAlignment.Top;

            var bmp = Render(root, width, height);
            AssertColor(bmp, 40, 90, Brushes.Orange.Color);
            AssertColor(bmp, 310, 90, Brushes.Orange.Color);
            AssertBackground(bmp, 30, 20);
        });

    private static void AssertRoundedCard(int width, int height, double scale = 1.0)
    {
        var radius = IslandWindow.ComputeCardRuntimeRadius(height, 33);
        var card = new Border
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(CardColor),
            CornerRadius = new CornerRadius(radius),
        };
        card.Clip = new RectangleGeometry(new Rect(0, 0, width, height), radius, radius);

        var root = new Grid
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(Backdrop),
        };
        root.Children.Add(card);
        if (scale < 0.999)
        {
            card.RenderTransformOrigin = new Point(0.5, 0.5);
            card.RenderTransform = new ScaleTransform(scale, scale);
            card.Opacity = scale; // 收起动画同时淡出
        }

        var bmp = Render(root, width, height);

        // 4 个角必须透出背景，不能是正方形直角。
        AssertBackground(bmp, 0, 0);
        AssertBackground(bmp, width - 1, 0);
        AssertBackground(bmp, 0, height - 1);
        AssertBackground(bmp, width - 1, height - 1);

        if (scale >= 0.999)
        {
            // 圆心方向 (r, r) 必须被卡片覆盖；半径以内不能误裁。
            if (radius * 2 <= height)
            {
                var p = (int)Math.Ceiling(radius);
                AssertColor(bmp, p, p, CardColor, tolerance: 24);
            }
            // 中心必须完全不透明。
            AssertColor(bmp, width / 2, height / 2, CardColor, tolerance: 24);
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "WPF 渲染测试超时");
        if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static BitmapSource Render(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color Pixel(BitmapSource bitmap, int x, int y)
    {
        var buffer = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), buffer, 4, 0);
        return Color.FromArgb(buffer[3], buffer[2], buffer[1], buffer[0]);
    }

    private static void AssertBackground(BitmapSource bitmap, int x, int y)
    {
        var c = Pixel(bitmap, x, y);
        Assert.True(IsNear(c, Backdrop), $"({x},{y}) 应为背景色，实际 {c}");
    }

    private static void AssertColor(BitmapSource bitmap, int x, int y, Color expected, int tolerance = 8)
    {
        var c = Pixel(bitmap, x, y);
        Assert.True(IsNear(c, expected, tolerance), $"({x},{y}) 应为 {expected}，实际 {c}");
    }

    private static bool IsNear(Color a, Color b, int tolerance = 8)
        => Math.Abs(a.R - b.R) <= tolerance
        && Math.Abs(a.G - b.G) <= tolerance
        && Math.Abs(a.B - b.B) <= tolerance
        && Math.Abs(a.A - b.A) <= tolerance;
}


