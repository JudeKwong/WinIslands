using WinIslands.Services;
using Xunit;

namespace WinIslands.Tests;

/// <summary>
/// Dock / 菜单栏的纯逻辑测试：布局与悬停放大曲线、应用列表合并规则、设置默认值与规范化。
/// 交互参考 MacDock（Yuniuy/MacDock，MIT）：悬停波峰为 cos⁴(π·d/(2R))。
/// </summary>
public sealed class DockTests
{
    [Fact]
    public void Magnification_IsMaxAtPointer_AndReachesOneAtRange()
    {
        var max = DockLayoutMath.DefaultMagnification;
        Assert.Equal(max, DockLayoutMath.ScaleForDistance(0.0, 140.0, max), 12);
        Assert.Equal(1.0, DockLayoutMath.ScaleForDistance(140.0, 140.0, max), 12);
        Assert.Equal(1.0, DockLayoutMath.ScaleForDistance(500.0, 140.0, max), 12);

        // cos⁴(π/4) = 1/4 → 1 + (max-1)/4
        Assert.Equal(1.0 + (max - 1.0) * 0.25, DockLayoutMath.ScaleForDistance(70.0, 140.0, max), 12);
        // 距离中点处 cos⁴(π/8) ≈ 0.7286
        Assert.InRange(DockLayoutMath.ScaleForDistance(35.0, 140.0, max), 1.38, 1.45);

        var prev = double.MaxValue;
        for (var d = 0.0; d <= 140.0; d += 5.0)
        {
            var s = DockLayoutMath.ScaleForDistance(d, 140.0, max);
            Assert.True(s <= prev + 1e-12);
            Assert.InRange(s, 1.0, max);
            prev = s;
        }
    }

    [Fact]
    public void Magnification_DisabledWhenReducedOrInvalid()
    {
        Assert.Equal(1.0, DockLayoutMath.ScaleForDistance(0.0, 140.0, 1.0), 12);
        Assert.Equal(1.0, DockLayoutMath.ScaleForDistance(double.NaN, 140.0, 1.6), 12);
        Assert.Equal(1.0, DockLayoutMath.ScaleForDistance(10.0, 0.0, 1.6), 12);
        // 非法倍率被规范化为默认值 1.6
        Assert.Equal(DockLayoutMath.DefaultMagnification, DockLayoutMath.NormalizeMagnification(double.NaN), 12);
        Assert.Equal(DockLayoutMath.MaxMagnification, DockLayoutMath.NormalizeMagnification(99), 12);
        Assert.Equal(DockLayoutMath.MinMagnification, DockLayoutMath.NormalizeMagnification(-2), 12);
        Assert.Equal(DockLayoutMath.DefaultIconSize, DockLayoutMath.NormalizeIconSize(double.NaN), 12);
        Assert.Equal(DockLayoutMath.MaxIconSize, DockLayoutMath.NormalizeIconSize(999), 12);
        Assert.Equal(DockLayoutMath.MinIconSize, DockLayoutMath.NormalizeIconSize(1), 12);
        Assert.Equal(DockLayoutMath.DefaultSpacing, DockLayoutMath.NormalizeSpacing(double.PositiveInfinity), 12);
        Assert.Equal(DockLayoutMath.DefaultRange, DockLayoutMath.NormalizeRange(double.NaN), 12);
    }

    [Fact]
    public void BaseCenters_AreSymmetric_AndEachIconCenteredInItsSlot()
    {
        const double icon = 52, gap = 6, window = 2560;
        var centers = DockLayoutMath.ComputeBaseCenters(5, window, icon, gap);
        Assert.Equal(5, centers.Length);
        var barWidth = DockLayoutMath.ComputeBaseBarWidth(5, icon, gap);
        Assert.Equal(2 * DockLayoutMath.BarPaddingX + 5 * icon + 4 * gap, barWidth, 12);
        var barLeft = (window - barWidth) / 2.0;
        Assert.Equal(barLeft + DockLayoutMath.BarPaddingX + icon / 2.0, centers[0], 9);
        for (var i = 1; i < centers.Length; i++)
            Assert.Equal(icon + gap, centers[i] - centers[i - 1], 9);
        Assert.Equal(window / 2.0, (centers[0] + centers[^1]) / 2.0, 9);

        var targets = DockLayoutMath.ComputeScaleTargets(centers, centers[2], 140.0, 1.6);
        Assert.Equal(1.6, targets[2], 12);
        Assert.True(targets[1] > 1.0 && targets[1] < targets[2]);
        Assert.True(targets[0] < targets[1]);
        Assert.Equal(targets[1], targets[3], 12); // 对称
    }

    [Fact]
    public void BarWidthAndCenters_ExpandWithScales_AndStayCentered()
    {
        var scales = new[] { 1.0, 1.6, 1.0 };
        const double icon = 50, gap = 8, window = 800;
        var width = DockLayoutMath.ComputeBarWidth(scales, icon, gap);
        Assert.Equal(2 * DockLayoutMath.BarPaddingX + 50 + 80 + 50 + 2 * gap, width, 12);
        var left = (window - width) / 2.0;
        var centers = DockLayoutMath.ComputeCenters(scales, left, icon, gap);
        Assert.Equal(left + DockLayoutMath.BarPaddingX + 25, centers[0], 9);
        Assert.Equal(left + DockLayoutMath.BarPaddingX + 50 + gap + 40, centers[1], 9);
        Assert.Equal(left + DockLayoutMath.BarPaddingX + 50 + gap + 80 + gap + 25, centers[2], 9);
        // 放大的中间图标槽位宽 80，左右对称
        Assert.Equal(window / 2.0, centers[1], 9);
        Assert.Equal(window / 2.0 - centers[0], centers[2] - window / 2.0, 9);
    }

    [Fact]
    public void EmptyDock_UsesOnlyPadding_AndPositiveWindowHeight()
    {
        Assert.Equal(2 * DockLayoutMath.BarPaddingX, DockLayoutMath.ComputeBaseBarWidth(0, 52, 6), 12);
        Assert.Empty(DockLayoutMath.ComputeBaseCenters(0, 2560, 52, 6));
        Assert.True(DockLayoutMath.ComputeWindowHeight(52, 1.6, 6, 8) > 52 * 1.6);
        Assert.True(DockLayoutMath.ComputeWindowHeight(52, 2.2, 6, 8) > DockLayoutMath.ComputeWindowHeight(52, 1.6, 6, 8));
    }

    [Fact]
    public void EntryBuilder_KeepsPinnedOrder_AppendsRunningOnlySorted_AndDeduplicates()
    {
        var running = new List<RunningAppInfo>
        {
            new(@"C:\Apps\Zeta.exe", "Zeta", new IntPtr(11)),
            new(@"C:\Apps\alpha.exe", "Alpha", new IntPtr(22)),
            new(@"C:\Apps\pinned.exe", "Pinned App", new IntPtr(33)),
            new(@"C:\Apps\pinned.exe", "Pinned App 2", new IntPtr(44)), // 同一 exe 只保留第一个
        };
        var pinned = new List<string> { @"C:\Apps\pinned.exe", @" C:\Apps\missing.exe ", @"c:\apps\PINNED.EXE", "" };

        var items = DockEntryBuilder.Build(pinned, running, includeRunning: true);

        Assert.Equal(4, items.Count);
        Assert.Equal(@"C:\Apps\pinned.exe", items[0].ExePath);
        Assert.True(items[0].IsPinned);
        Assert.True(items[0].IsRunning);
        Assert.Equal(new IntPtr(33), items[0].WindowHandle);
        Assert.Equal("Pinned App", items[0].Name);

        Assert.Equal(@"C:\Apps\missing.exe", items[1].ExePath);
        Assert.True(items[1].IsPinned);
        Assert.False(items[1].IsRunning);
        Assert.Equal(IntPtr.Zero, items[1].WindowHandle);

        // 运行中但未固定的按名称排序：Alpha、Zeta
        Assert.Equal("Alpha", items[2].Name);
        Assert.False(items[2].IsPinned);
        Assert.True(items[2].IsRunning);
        Assert.Equal(new IntPtr(22), items[2].WindowHandle);
        Assert.Equal("Zeta", items[3].Name);
        Assert.Equal(new IntPtr(11), items[3].WindowHandle);
        // key 唯一
        Assert.Equal(items.Count, items.Select(i => i.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void EntryBuilder_CanHideRunningApps()
    {
        var running = new List<RunningAppInfo> { new(@"C:\Apps\OnlyRunning.exe", "OnlyRunning", new IntPtr(7)) };
        var onlyPinned = DockEntryBuilder.Build(new[] { @"C:\Apps\Pin.exe" }, running, includeRunning: false);
        Assert.Single(onlyPinned);
        Assert.Equal(@"C:\Apps\Pin.exe", onlyPinned[0].ExePath);
        Assert.False(onlyPinned[0].IsRunning);

        var none = DockEntryBuilder.Build(Array.Empty<string>(), running, includeRunning: false);
        Assert.Empty(none);
        var all = DockEntryBuilder.Build(Array.Empty<string>(), running, includeRunning: true);
        Assert.Single(all);
        Assert.Equal(new IntPtr(7), all[0].WindowHandle);
    }

    [Fact]
    public void EntryBuilder_NullInputs_ReturnEmpty()
    {
        Assert.Empty(DockEntryBuilder.Build(null, null, includeRunning: true));
        Assert.Empty(DockEntryBuilder.Build(null, null, includeRunning: false));
    }

    [Fact]
    public void AppSettings_DockAndMenuBarDefaults_AreSaneAndNormalized()
    {
        var s = new AppSettings();
        Assert.False(s.DockEnabled); // Dock 与菜单栏默认关闭
        Assert.False(s.DockAutoHide); // Dock 现在默认常驻显示
        Assert.True(s.DockReserveSpace); // 默认只预留 Dock 实际条带，保证窗口不被覆盖
        Assert.True(s.DockShowRunningApps);
        Assert.InRange(s.DockIconSize, DockLayoutMath.MinIconSize, DockLayoutMath.MaxIconSize);
        Assert.InRange(s.DockMagnification, DockLayoutMath.MinMagnification, DockLayoutMath.MaxMagnification);
        Assert.InRange(s.DockMagnificationRange, DockLayoutMath.MinRange, DockLayoutMath.MaxRange);
        Assert.False(s.MenuBarEnabled);
        Assert.True(s.MenuBarShowClock);
        Assert.True(s.MenuBarShowDate);
        Assert.InRange(s.MenuBarHeight, 22.0, 40.0);
        Assert.InRange(s.MenuBarOpacity, 0.2, 1.0);
        Assert.NotNull(s.DockPinnedApps);
        Assert.DoesNotContain(s.DockPinnedApps, p => string.IsNullOrWhiteSpace(p));

        s.DockIconSize = 999;
        s.DockMagnification = double.NaN;
        s.DockIconSpacing = -5;
        s.DockBottomMargin = 400;
        s.DockMagnificationRange = 9999;
        s.DockPinnedApps = null!;
        s.MenuBarHeight = double.NaN;
        s.MenuBarOpacity = 9;
        s.NormalizeNonFiniteValues();
        Assert.Equal(DockLayoutMath.MaxIconSize, s.DockIconSize, 9);
        Assert.Equal(DockLayoutMath.DefaultMagnification, s.DockMagnification, 9);
        Assert.Equal(0.0, s.DockIconSpacing, 9);
        Assert.Equal(DockLayoutMath.MaxBottomMargin, s.DockBottomMargin, 9);
        Assert.Equal(DockLayoutMath.MaxRange, s.DockMagnificationRange, 9);
        Assert.NotNull(s.DockPinnedApps);
        Assert.Equal(28.0, s.MenuBarHeight, 9);
        Assert.Equal(1.0, s.MenuBarOpacity, 9);
    }

    [Fact]
    public void AppSettings_Clone_CopiesDockPinnedList()
    {
        var s = new AppSettings { DockPinnedApps = new List<string> { @"C:\a.exe", @"C:\b.exe" } };
        var c = s.Clone();
        Assert.NotSame(s.DockPinnedApps, c.DockPinnedApps);
        Assert.Equal(s.DockPinnedApps, c.DockPinnedApps);
        c.DockPinnedApps.Add(@"C:\c.exe");
        Assert.Equal(2, s.DockPinnedApps.Count);
    }

    [Fact]
    public void EntryBuilder_RecentsSitBetweenPinnedAndRunning_WithLimitAndDedupe()
    {
        var running = new List<RunningAppInfo>
        {
            new(@"C:\Apps\B.exe", "B", new IntPtr(2)) { Windows = new[] { new DockWindowInfo(new IntPtr(2), "B (3)", 3) }, Badge = 3 },
            new(@"C:\Apps\C.exe", "C", new IntPtr(3)),
        };
        var pinned = new[] { @"C:\Apps\Pinned.exe" };
        var recents = new[] { @"C:\Apps\B.exe", @"C:\Apps\Pinned.exe", @"C:\Apps\A.exe", @"C:\Apps\D.exe", @"C:\Apps\E.exe", @"C:\Apps\B.exe", " " };

        var items = DockEntryBuilder.Build(pinned, running, includeRunning: true, recents, includeRecents: true, maxRecents: 3);

        // 顺序：固定 → 最近（最多 3 个、跳过已固定、去重）→ 仅运行中
        Assert.Equal(5, items.Count);
        Assert.Equal(@"C:\Apps\Pinned.exe", items[0].ExePath);
        Assert.False(items[0].IsRecent);

        Assert.Equal(@"C:\Apps\B.exe", items[1].ExePath);
        Assert.True(items[1].IsRecent);
        Assert.True(items[1].IsRunning);
        Assert.Equal(3, items[1].Badge);
        Assert.Single(items[1].Windows);
        Assert.Equal("B (3)", items[1].Windows[0].Title);
        Assert.Equal(new IntPtr(2), items[1].WindowHandle);

        Assert.Equal(@"C:\Apps\A.exe", items[2].ExePath);
        Assert.True(items[2].IsRecent);
        Assert.False(items[2].IsRunning);

        Assert.Equal(@"C:\Apps\D.exe", items[3].ExePath);
        Assert.True(items[3].IsRecent);

        // 第 4 个 recent（E）超出上限被截掉；仅运行中的 C 追加在最近之后
        Assert.Equal(@"C:\Apps\C.exe", items[4].ExePath);
        Assert.False(items[4].IsRecent);
        Assert.DoesNotContain(items, i => string.Equals(i.ExePath, @"C:\Apps\E.exe", StringComparison.OrdinalIgnoreCase));

        var noRecents = DockEntryBuilder.Build(pinned, running, includeRunning: true, recents, includeRecents: false);
        Assert.DoesNotContain(noRecents, i => i.IsRecent);
        Assert.Equal(3, noRecents.Count); // pinned + B + C
    }

    [Fact]
    public void ExtractBadge_ParsesEnglishAndFullWidthParentheses()
    {
        Assert.Equal(3, DockRunningApps.ExtractBadge("(3) Telegram"));
        Assert.Equal(12, DockRunningApps.ExtractBadge("Inbox (12)"));
        Assert.Equal(5, DockRunningApps.ExtractBadge("（5）消息"));
        Assert.Equal(0, DockRunningApps.ExtractBadge("No badge here"));
        Assert.Equal(0, DockRunningApps.ExtractBadge(null));
        Assert.Equal(0, DockRunningApps.ExtractBadge("empty ()"));
        Assert.Equal(999, DockRunningApps.ExtractBadge("Big (10000)"));
        Assert.Equal(7, DockRunningApps.ExtractBadge("(1) and (7)"));
    }

    [Fact]
    public void NewDockSettings_DefaultParityValues()
    {
        var s = new AppSettings();
        Assert.True(s.DockShowRecents);
        Assert.True(s.DockShowAppsEntry);
        Assert.True(s.DockShowDownloads);
        Assert.True(s.DockShowTrash);
        Assert.True(s.DockBadges);
        Assert.False(s.DockHideTaskbar);
        Assert.True(s.MenuBarTransparent); // 菜单栏默认全透明（无底板 / 无玻璃）
        Assert.Empty(s.DockRecentApps ?? new List<string>());
        Assert.Equal(38.0, s.DockIconSize, 9);
        Assert.Equal(1.55, s.DockMagnification, 9);
        Assert.Equal(9.0, s.DockIconSpacing, 9);
        Assert.Equal(141.0, s.DockMagnificationRange, 9);
    }

    [Fact]
    public void MenuBarGap_FollowsIslandWidthAndCentre()
    {
        var bar = new System.Windows.Rect(0, 0, 2560, 28);
        var compact = new System.Windows.Rect(1110, 6, 340, 56);
        var expanded = new System.Windows.Rect(1070.5, 6, 419, 140);

        var a = MenuBarGapMath.Compute(compact, bar);
        Assert.NotNull(a);
        Assert.Equal(1100.0, a!.Value.Left, 6);
        Assert.Equal(360.0, a.Value.Width, 6);

        // 岛展开到 419 宽：缺口随之变宽（相对还多 79 DIP）。
        var b = MenuBarGapMath.Compute(expanded, bar);
        Assert.NotNull(b);
        Assert.Equal(1060.5, b!.Value.Left, 6);
        Assert.Equal(439.0, b.Value.Width, 6);
        Assert.True(b.Value.Width > a.Value.Width);
    }

    [Fact]
    public void MenuBarGap_IsNullWhenIslandHiddenOrOutsideTheBarBand()
    {
        var bar = new System.Windows.Rect(0, 0, 2560, 28);
        Assert.Null(MenuBarGapMath.Compute(null, bar));
        Assert.Null(MenuBarGapMath.Compute(System.Windows.Rect.Empty, bar));
        Assert.Null(MenuBarGapMath.Compute(new System.Windows.Rect(1110, 40, 340, 56), bar)); // 岛被拖到菜单栏下方
        Assert.Null(MenuBarGapMath.Compute(new System.Windows.Rect(-400, 6, 340, 56), bar));
        Assert.Null(MenuBarGapMath.Compute(new System.Windows.Rect(2600, 6, 340, 56), bar));
    }

    [Fact]
    public void MenuBarGap_ClampsToBarEdges_AndHonoursBarOrigin()
    {
        var bar = new System.Windows.Rect(0, 0, 400, 28);
        var left = MenuBarGapMath.Compute(new System.Windows.Rect(0, 6, 340, 56), bar);
        Assert.NotNull(left);
        Assert.Equal(0.0, left!.Value.Left, 6);
        Assert.Equal(350.0, left.Value.Width, 6); // 左侧 padding 被边界裁掉 10

        var right = MenuBarGapMath.Compute(new System.Windows.Rect(340, 6, 340, 56), bar);
        Assert.NotNull(right);
        Assert.Equal(330.0, right!.Value.Left, 6);
        Assert.Equal(70.0, right.Value.Width, 6); // 右侧剩余宽度

        var shifted = MenuBarGapMath.Compute(new System.Windows.Rect(1200, 6, 340, 56), new System.Windows.Rect(1000, 0, 2560, 28));
        Assert.NotNull(shifted);
        Assert.Equal(190.0, shifted!.Value.Left, 6);
        Assert.Equal(360.0, shifted.Value.Width, 6);
    }

    [Fact]
    public void TaskbarFavorites_SplitsPinnedListsInOrder_AndStopsAtDamage()
    {
        static void Append(List<byte> target, byte[] list, bool last)
        {
            target.AddRange(BitConverter.GetBytes(list.Length));
            target.AddRange(list);
            target.Add(last ? (byte)0xFF : (byte)0x00);
        }

        var first = new byte[] { 4, 0, 1, 2, 0, 0 };
        var second = new byte[] { 3, 0, 9, 5, 0, 7, 7, 7, 0, 0 };
        var blob = new List<byte> { 0 }; // 版本字节
        Append(blob, first, last: false);
        Append(blob, second, last: true);

        var lists = WindowsTaskbarPins.SplitPinnedItemLists(blob.ToArray());
        Assert.Equal(2, lists.Count);
        Assert.Equal(first, lists[0]);
        Assert.Equal(second, lists[1]);

        // 第二项长度越界：保留第一项，不产生垃圾
        var damaged = blob.ToArray();
        damaged[1 + 4 + first.Length + 1] = 0xFF;
        damaged[1 + 4 + first.Length + 2] = 0xFF;
        damaged[1 + 4 + first.Length + 3] = 0xFF;
        damaged[1 + 4 + first.Length + 4] = 0x7F;
        Assert.Single(WindowsTaskbarPins.SplitPinnedItemLists(damaged));
        Assert.Empty(WindowsTaskbarPins.SplitPinnedItemLists(new byte[] { 0 }));
    }

    [Fact]
    public void TaskbarPins_MergeOrder_PutsPinnedTaskbarAppsFirst_AndKeepsDockOnlyPins()
    {
        var current = new[] { @"C:\Tools\C.exe", @"C:\Tools\A.exe", @"C:\DockOnly.exe" };
        var pins = new[]
        {
            new TaskbarPinInfo("A", @"C:\Tools\A.exe"),
            new TaskbarPinInfo("Microsoft Store", null), // Store 应用解析不到 exe → 跳过并提示
            new TaskbarPinInfo("C", @"c:\tools\c.exe"),
            new TaskbarPinInfo("A again", @"C:\Tools\A.exe"),
        };

        var merged = WindowsTaskbarPins.MergePinnedOrder(current, pins, out var synced, out var skipped);

        Assert.Equal(2, synced);
        Assert.Equal(new[] { "Microsoft Store" }, skipped);
        Assert.Equal(new[] { @"C:\Tools\A.exe", @"c:\tools\c.exe", @"C:\DockOnly.exe" }, merged);
    }

    [Fact]
    public void MenuBarNotch_HugsIslandCornerRadius_InsteadOfBoxyRectangle()
    {
        var bar = new System.Windows.Rect(0, 0, 2560, 28);
        var card = new IslandCardShape(new System.Windows.Rect(1127.0, 6.0, 305.0, 56.0), 28.0);
        var hole = MenuBarGapMath.BuildNotchHole(card, bar, 4.0);
        Assert.NotNull(hole);

        // 顶边：缺口宽度等于岛顶部平直段 + 外扩（305 + 8 − 2×32 = 249），而不是旧方框的整宽 313。
        Assert.True(hole!.FillContains(new System.Windows.Point(1280, 1)));
        Assert.True(hole.FillContains(new System.Windows.Point(1280 + 122, 1)));
        Assert.False(hole.FillContains(new System.Windows.Point(1280 + 128, 1)));

        // 向下顺着岛体的圆肩逐渐变宽（紧贴圆角、自上而下等宽的不是矩形）。
        Assert.False(hole.FillContains(new System.Windows.Point(1280 + 140, 1)));
        Assert.True(hole.FillContains(new System.Windows.Point(1280 + 140, 20)));
        Assert.False(hole.FillContains(new System.Windows.Point(1280 + 165, 20)));
        Assert.True(hole.FillContains(new System.Windows.Point(1280, 26)));

        // 岛在菜单栏垂直范围之外 → 不产生缺口。
        Assert.Null(MenuBarGapMath.BuildNotchHole(new IslandCardShape(new System.Windows.Rect(1127, 60, 305, 56), 28), bar, 4.0));
    }

    [Fact]
    public void SettingsMigration_V11_TurnsDockAutoHideOffOnce()
    {
        var old = new AppSettings { Version = 10, DockAutoHide = true };
        Assert.True(AppSettings.ApplyDockVisibleByDefaultV11(old));
        Assert.False(old.DockAutoHide);
        Assert.Equal(11, old.Version);

        // 已迁移到 v11 后再次打开自动隐藏：后续加载必须尊重用户选择，不重复覆盖。
        old.DockAutoHide = true;
        Assert.False(AppSettings.ApplyDockVisibleByDefaultV11(old));
        Assert.True(old.DockAutoHide);
        Assert.True(AppSettings.CurrentVersion >= 11);
    }

    [Fact]
    public void SettingsMigration_V12_TurnsDockAndMenuBarOffOnce()
    {
        var old = new AppSettings { Version = 11, DockEnabled = true, MenuBarEnabled = true };
        Assert.True(AppSettings.ApplyCompanionsOffByDefaultV12(old));
        Assert.False(old.DockEnabled);
        Assert.False(old.MenuBarEnabled);
        Assert.Equal(12, old.Version);

        // 迁移后用户手动重新打开，后续加载必须保留该选择。
        old.DockEnabled = true;
        old.MenuBarEnabled = true;
        Assert.False(AppSettings.ApplyCompanionsOffByDefaultV12(old));
        Assert.True(old.DockEnabled);
        Assert.True(old.MenuBarEnabled);
        Assert.Equal(AppSettings.CurrentVersion, 12);
    }
}
