using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WinIslands.Glass;
using WinIslands.Services;
using WinIslands.UI;
using Xunit;

namespace WinIslands.Tests;

/// <summary>
/// 右键菜单液态玻璃的回归测试：
///   · MenuStyle.xaml 的模板里确实有玻璃图层与底板（菜单玻璃全靠这两个模板部件）；
///   · 菜单材质比灵动岛卡片更实，并且用户的自定义参数也被夹到可读范围；
///   · 菜单没打开 / 模式关闭时，控制器什么也不做。
/// 需要真实弹出菜单的检查是手动冒烟（<c>WI_UI_SMOKE=1</c>），不进 CI：它会真的占一下鼠标。
/// </summary>
public class GlassMenuTests
{
    private static AppSettings Settings() => new();

    // ── 模板接线 ──

    [Fact]
    public void MenuTemplate_ContainsGlassLayerAndFrame()
    {
        RunOnSta(() =>
        {
            var menu = new ContextMenu();
            menu.Style = MenuStyle()[(object)typeof(ContextMenu)] as Style;
            Assert.NotNull(menu.Style);
            Assert.True(menu.ApplyTemplate());

            var layer = menu.Template!.FindName("MenuGlassSurface", menu);
            var frame = menu.Template.FindName("MenuFrame", menu);

            Assert.IsType<LiquidGlassLayer>(layer);
            Assert.IsType<Border>(frame);
            // 图层必须在底板下面，否则玻璃会被底板整块盖住。
            Assert.Equal(13.0, ((LiquidGlassLayer)layer!).CornerRadius, 3);
        });
    }

    // ── 材质取值 ──

    [Fact]
    public void MenuMaterial_IsMoreOpaqueAndMoreBlurredThanTheIsland()
    {
        var island = GlassMaterials.Build(Settings(), GlassSurfaceKind.Island);
        var menu = GlassMaterials.Build(Settings(), GlassSurfaceKind.Menu, 0x1C1C22);

        Assert.True(menu.Transparency < island.Transparency,
            $"菜单应当更实：menu={menu.Transparency}, island={island.Transparency}");
        Assert.True(menu.Blur > island.Blur,
            $"菜单应当更糊：menu={menu.Blur}, island={island.Blur}");
        Assert.True(menu.Refraction <= GlassMaterials.MenuMaxRefraction);
        Assert.True(menu.Edge <= GlassMaterials.MenuMaxEdge);
        Assert.True(menu.Dispersion <= GlassMaterials.MenuMaxDispersion);
        Assert.Equal(0x1C1C22u, menu.Tint);
    }

    [Fact]
    public void MenuMaterial_ClampsCustomParametersToReadableRange()
    {
        var settings = Settings();
        settings.LiquidGlassUseCustomParameters = true;
        settings.LiquidGlassTransparency = 0.99;   // 几乎全透
        settings.LiquidGlassBlur = 0.0;            // 完全不糊
        settings.LiquidGlassRefraction = 70;
        settings.LiquidGlassEdge = 60;
        settings.LiquidGlassDispersion = 0.9;

        var menu = GlassMaterials.Build(settings, GlassSurfaceKind.Menu, 0xF7F8FC);

        Assert.Equal(GlassMaterials.MenuMaxTransparency, menu.Transparency, 6);
        Assert.Equal(GlassMaterials.MenuMinBlur, menu.Blur, 6);
        Assert.Equal(GlassMaterials.MenuMaxRefraction, menu.Refraction, 6);
        Assert.Equal(GlassMaterials.MenuMaxEdge, menu.Edge, 6);
        Assert.Equal(GlassMaterials.MenuMaxDispersion, menu.Dispersion, 6);
        Assert.Equal(0xF7F8FCu, menu.Tint);
    }

    [Fact]
    public void IslandMaterial_KeepsCustomParametersUnclamped()
    {
        var settings = Settings();
        settings.LiquidGlassUseCustomParameters = true;
        settings.LiquidGlassTransparency = 0.99;
        settings.LiquidGlassBlur = 0.0;

        var island = GlassMaterials.Build(settings, GlassSurfaceKind.Island);

        Assert.Equal(0.99, island.Transparency, 6);
        Assert.Equal(0.0, island.Blur, 6);
    }

    [Fact]
    public void BothSurfaces_DisableTheMaterialShadow()
    {
        Assert.Equal(0, GlassMaterials.Build(Settings(), GlassSurfaceKind.Island).Shadow, 6);
        Assert.Equal(0, GlassMaterials.Build(Settings(), GlassSurfaceKind.Menu, 0xFFFFFF).Shadow, 6);
        Assert.Equal(0, GlassMaterials.Build(Settings(), GlassSurfaceKind.Settings, 0xFFFFFF).Shadow, 6);
    }

    // ── 设置窗口（整窗大小的文字表面，比菜单还实） ──

    [Fact]
    public void SettingsMaterial_IsTheMostOpaqueSurface()
    {
        var island = GlassMaterials.Build(Settings(), GlassSurfaceKind.Island);
        var menu = GlassMaterials.Build(Settings(), GlassSurfaceKind.Menu, 0x1C1C22);
        var settings = GlassMaterials.Build(Settings(), GlassSurfaceKind.Settings, 0x1C1C22);

        Assert.True(settings.Transparency < menu.Transparency,
            $"设置窗口应当比菜单更实：settings={settings.Transparency}, menu={menu.Transparency}");
        Assert.True(settings.Blur > menu.Blur,
            $"设置窗口应当比菜单更糊：settings={settings.Blur}, menu={menu.Blur}");
        Assert.True(settings.Transparency < island.Transparency);
        Assert.True(settings.Refraction <= GlassMaterials.SettingsMaxRefraction);
        Assert.True(settings.Edge <= GlassMaterials.SettingsMaxEdge);
        Assert.Equal(0x1C1C22u, settings.Tint);
    }

    [Fact]
    public void SettingsMaterial_ClampsCustomParametersToReadableRange()
    {
        var settings = Settings();
        settings.LiquidGlassUseCustomParameters = true;
        settings.LiquidGlassTransparency = 1.0;
        settings.LiquidGlassBlur = 0.0;
        settings.LiquidGlassRefraction = 80;
        settings.LiquidGlassEdge = 80;
        settings.LiquidGlassDispersion = 1.0;

        var material = GlassMaterials.Build(settings, GlassSurfaceKind.Settings, 0xF2F2F7);

        Assert.Equal(GlassMaterials.SettingsMaxTransparency, material.Transparency, 6);
        Assert.Equal(GlassMaterials.SettingsMinBlur, material.Blur, 6);
        Assert.Equal(GlassMaterials.SettingsMaxRefraction, material.Refraction, 6);
        Assert.Equal(GlassMaterials.SettingsMaxEdge, material.Edge, 6);
        Assert.Equal(GlassMaterials.SettingsMaxDispersion, material.Dispersion, 6);
        Assert.Equal(0xF2F2F7u, material.Tint);
    }

    [Fact]
    public void IdleFrameInterval_IsClampedAndDefaultsToTwentyFps()
    {
        RunOnSta(() =>
        {
            var layer = new LiquidGlassLayer();
            Assert.Equal(50, layer.IdleFrameIntervalMs);   // 灵动岛默认 20fps
            layer.IdleFrameIntervalMs = 5;
            Assert.Equal(16, layer.IdleFrameIntervalMs);
            layer.IdleFrameIntervalMs = 5000;
            Assert.Equal(1000, layer.IdleFrameIntervalMs);
            layer.IdleFrameIntervalMs = 100;               // 设置窗口用 10fps
            Assert.Equal(100, layer.IdleFrameIntervalMs);
            layer.Dispose();
        });
    }

    [Theory]
    [InlineData("#123456", 0x123456u)]
    [InlineData("12ab34", 0x12AB34u)]
    [InlineData("#GGGGGG", 0xFFFFFFu)]
    [InlineData("", 0xFFFFFFu)]
    public void TintParsing_FollowsTheSameRulesAsTheSettingsPage(string raw, uint expected)
        => Assert.Equal(expected, GlassMaterials.ParseTint(raw, 0xFFFFFF));

    // ── 控制器守卫 ──

    [Fact]
    public void Controller_DoesNothingWhenTheMenuIsClosed()
    {
        RunOnSta(() =>
        {
            var menu = new ContextMenu();
            menu.Style = MenuStyle()[(object)typeof(ContextMenu)] as Style;
            using var controller = new MenuGlass(menu, _ => GlassMaterial.Liquid());

            Assert.False(controller.TryEnable());
            Assert.False(controller.IsGlassApplied);
        });
    }

    [Fact]
    public void Controller_DoesNothingWhenTheModeIsOff()
    {
        RunOnSta(() =>
        {
            var menu = new ContextMenu();
            menu.Style = MenuStyle()[(object)typeof(ContextMenu)] as Style;
            using var controller = new MenuGlass(menu, _ => null);

            Assert.False(controller.TryEnable());
            Assert.False(controller.IsGlassApplied);
        });
    }

    // ── 手动冒烟：真的弹出一次菜单（默认跳过） ──

    [Fact]
    public void Controller_AppliesGlassOverARealPopup_WhenSmokeEnabled()
    {
        if (Environment.GetEnvironmentVariable("WI_UI_SMOKE") != "1") return;

        RunOnSta(() =>
        {
            var host = new Window
            {
                Width = 2, Height = 2, Left = -32000, Top = -32000,
                WindowStyle = WindowStyle.None, AllowsTransparency = true,
                ShowInTaskbar = false, Opacity = 0,
            };
            host.Show();

            var menu = new ContextMenu
            {
                PlacementTarget = host,
                Placement = PlacementMode.AbsolutePoint,
                HorizontalOffset = -31990,
                VerticalOffset = -31990,
            };
            menu.Resources.MergedDictionaries.Add(MenuStyle());
            menu.Items.Add(new MenuItem { Header = "测试" });

            using var controller = new MenuGlass(menu, tint =>
                GlassMaterials.Build(Settings(), GlassSurfaceKind.Menu, tint));

            menu.IsOpen = true;
            Pump(TimeSpan.FromMilliseconds(600));
            var applied = controller.IsGlassApplied;
            menu.IsOpen = false;
            Pump(TimeSpan.FromMilliseconds(100));
            host.Close();

            Console.WriteLine("MenuGlass applied=" + applied);
            Assert.True(applied, "真实 Popup 上没能启用玻璃（见日志里的 MenuGlass 警告）");
        });
    }

    // ── 工具 ──

    private static ResourceDictionary MenuStyle() => new()
    {
        Source = new Uri("pack://application:,,,/WinIslands;component/UI/MenuStyle.xaml", UriKind.Absolute),
    };

    private static void Pump(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = duration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new AggregateException(failure);
    }
}
