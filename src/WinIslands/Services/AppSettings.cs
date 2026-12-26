using System.Text.Json;
using System.Text.Json.Serialization;

using System.IO;

namespace WinIslands.Services;

public enum IslandPosition { Center, Right }

/// <summary>一个媒体程序的配置：是否启用 + 在列表中的位置即优先级。</summary>
public class MediaAppEntry
{
    public string Key { get; set; } = "";   // SMTC SourceAppUserModelId（如 Cider.exe、Spotify.exe）
    public bool Enabled { get; set; } = true;
}
public enum ThemeMode { Auto, Light, Dark }
public enum MonitorSelection { Primary, All, Index }

/// <summary>灵动岛组件开关：无歌曲播放时（Idle）与有歌曲播放时（Playing）可分别勾选。</summary>
public sealed class ComponentFlags
{
    public bool TimeWhenIdle { get; set; } = true;
    public bool TimeWhenPlaying { get; set; } = false;
    public bool WeatherWhenIdle { get; set; } = false;
    public bool WeatherWhenPlaying { get; set; } = false;
    public bool CoverWhenIdle { get; set; } = false;
    public bool CoverWhenPlaying { get; set; } = true;
    public bool TitleWhenIdle { get; set; } = false;
    public bool TitleWhenPlaying { get; set; } = true;
    public bool ArtistWhenIdle { get; set; } = false;
    public bool ArtistWhenPlaying { get; set; } = true;
    public bool LyricsWhenIdle { get; set; } = false;
    public bool LyricsWhenPlaying { get; set; } = true;
    public bool ProgressWhenIdle { get; set; } = false;
    public bool ProgressWhenPlaying { get; set; } = false;
    public bool DateWhenIdle { get; set; } = false;
    public bool DateWhenPlaying { get; set; } = false;
    public bool CpuWhenIdle { get; set; } = false;
    public bool CpuWhenPlaying { get; set; } = false;
    public bool RamWhenIdle { get; set; } = false;
    public bool RamWhenPlaying { get; set; } = false;
    public bool GpuWhenIdle { get; set; } = false;
    public bool GpuWhenPlaying { get; set; } = false;
    public bool MicWhenIdle { get; set; } = false;
    public bool MicWhenPlaying { get; set; } = false;
    public bool CamWhenIdle { get; set; } = false;
    public bool CamWhenPlaying { get; set; } = false;
    public bool NetWhenIdle { get; set; } = false;
    public bool NetWhenPlaying { get; set; } = false;
    public bool BatteryWhenIdle { get; set; } = false;
    public bool BatteryWhenPlaying { get; set; } = false;
    public bool VolumeWhenIdle { get; set; } = false;
    public bool VolumeWhenPlaying { get; set; } = true;
    public bool CapsLockWhenIdle { get; set; } = false;
    public bool CapsLockWhenPlaying { get; set; } = false;
    public bool DiskWhenIdle { get; set; } = false;         // 磁盘剩余空间（系统盘）
    public bool DiskWhenPlaying { get; set; } = false;
    public bool InputMethodWhenIdle { get; set; } = false;   // 输入法状态（中/英 + 输入法名）
    public bool InputMethodWhenPlaying { get; set; } = false;
    public bool QuickTogglesWhenIdle { get; set; } = false;  // 快捷开关（WiFi/蓝牙/夜间模式/静音）
    public bool QuickTogglesWhenPlaying { get; set; } = false;
}

/// <summary>插件组件在「组件设置」页的显隐勾选（空闲/播放两列，独立于插件输出里的 show_when_*）。</summary>
public sealed class PluginComponentFlags
{
    public bool Idle { get; set; } = true;
    public bool Playing { get; set; } = true;
}

/// <summary>已配对设备（仅保存令牌的 SHA-256 摘要，不保存明文）。</summary>
public sealed class IslandPairedDevice
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime LastSeenAt { get; set; } = DateTime.MinValue;
    public string LastAddress { get; set; } = "";
}

/// <summary>Persisted user configuration. JSON at %APPDATA%\WinIslands\settings.json.</summary>
public sealed class AppSettings
{
    public const int CurrentVersion = 12;

    public int Version { get; set; } = CurrentVersion;

    // ── Appearance ─────────────────────────────────────────────
    public string Language { get; set; } = "zh-CN";
    public bool OnboardingCompleted { get; set; } = false;   // 首次启动引导是否已完成（旧配置文件迁移时视为已完成）
    public ThemeMode Theme { get; set; } = ThemeMode.Auto;
    public bool ThemeScheduledEnabled { get; set; } = false;   // 明暗主题定时切换（仅 Theme=Auto 时生效）
    public int ThemeScheduleDarkStartHour { get; set; } = 19;  // 定时切换：深色开始小时
    public int ThemeScheduleDarkEndHour { get; set; } = 7;     // 定时切换：深色结束小时
    public string AccentColor { get; set; } = "#007AFF";
    public IslandPosition Position { get; set; } = IslandPosition.Center;
    public MonitorSelection Monitor { get; set; } = MonitorSelection.Primary;
    public int MonitorIndex { get; set; } = 0;
    public double OffsetX { get; set; } = 0;
    public double OffsetY { get; set; } = 6;
    public double Opacity { get; set; } = 1.0;
    public bool EdgeSnapEnabled { get; set; } = true;        // 拖动松手自动吸附屏幕边缘/居中
    public bool FullScreenAutoHideEnabled { get; set; } = true;   // 全屏（视频/游戏/演示）时自动隐藏灵动岛
    public bool HideOnMaximizeEnabled { get; set; } = true;   // 最大化窗口时也隐藏灵动岛（关闭后仅真正全屏才隐藏）
    public bool LockScreenAutoHideEnabled { get; set; } = true;   // 锁屏（Win+L/远程桌面断开）时自动隐藏灵动岛，解锁后恢复
    public bool AutoRestartOnCrash { get; set; } = true;    // 崩溃后自动重启（延迟助手等待旧进程退出，避免单实例冲突）
    public bool AutoRestartOnHang { get; set; } = true;     // UI 连续 30 秒无响应时自动恢复重启
    public double? IslandManualLeft { get; set; }            // 手动拖动后的窗口 Left（DIP）；null=跟随默认定位
    public double? IslandManualTop { get; set; }             // 手动拖动后的窗口 Top（DIP）；null=跟随默认定位

    // ── 液态玻璃（Liquid Glass，材质参数移植自 Atrium Desktop，MIT）──
    // Off = 关闭（用改动前的不透明外观）| Liquid = 通透 | Frosted = 磨砂
    public string LiquidGlassMode { get; set; } = "Liquid";
    // 打开后，下面这组数值覆盖所选预设（设置页「自定义参数」）
    public bool LiquidGlassUseCustomParameters { get; set; } = false;
    public double LiquidGlassTransparency { get; set; } = 0.95;  // 0 = 全染色，1 = 全透明
    public double LiquidGlassBlur { get; set; } = 0.10;          // 0 = 清晰背景，1 = 完全磨砂
    public double LiquidGlassRefraction { get; set; } = 30;      // 边沿最大折射位移（DIP）
    public double LiquidGlassEdge { get; set; } = 24;            // 折射边沿宽度（DIP）
    public double LiquidGlassDispersion { get; set; } = 0.30;    // 色散（通道位移相对差）
    public double LiquidGlassHighlight { get; set; } = 0.80;     // 边沿高光强度
    public double LiquidGlassShadow { get; set; } = 0;           // 投影强度（卡片内没有投影空间，默认 0）
    public string LiquidGlassTint { get; set; } = "#FFFFFF";     // 玻璃染色

    // ── 插件声明的组件 / 页面：用户在这些页里的开关与顺序 ──
    // 键统一为 "插件id/条目id"；没写过就用插件声明的默认值。
    public Dictionary<string, bool> PluginComponentDisabled { get; set; } = new();
    public Dictionary<string, int> PluginComponentOrder { get; set; } = new();
    public Dictionary<string, bool> PluginPageHidden { get; set; } = new();
    public Dictionary<string, int> PluginPageOrder { get; set; } = new();

    // ── 组件图标定制（Key=组件 Kind，Value=图标字符；空字典表示全部用默认字形）──
    public Dictionary<string, string> ComponentIcons { get; set; } = new();

    // ── Behavior ───────────────────────────────────────────────
    public bool IsLocked { get; set; } = true;   // 上锁后不可拖动，解锁后可拖动
    public bool HideWhenNoMedia { get; set; } = true;
    public bool IslandAlwaysVisible { get; set; } = false;   // 常驻：始终显示（无视媒体/暂停）
    public bool ShowMediaInfo { get; set; } = true;              // 是否显示媒体播放信息（歌名/封面/歌词等）
    public bool ReduceMotion { get; set; } = false;             // 减少动态效果（无障碍/省电）
    public bool GlobalHotkeysEnabled { get; set; } = true;         // 全局快捷键
    public string DoubleClickAction { get; set; } = "PlayPause";   // 双击灵动岛快捷动作：PlayPause | OpenSettings | None
    public string MiddleClickAction { get; set; } = "PlayPause";   // 中键单击灵动岛快捷动作（与双击动作同值域）
    // ── 交互自定义 ──
    public bool HoverExpandEnabled { get; set; } = true;      // 鼠标悬停自动展开
    public int HoverExpandDelayMs { get; set; } = 200;        // 悬停展开延迟（0~1500ms）
    public int HoverCollapseDelayMs { get; set; } = 120;      // 移开鼠标后收起延迟（0~2000ms）
    public bool WheelPageNavigationEnabled { get; set; } = true;  // 展开模式滚轮切页
    public bool WheelPageInvertDirection { get; set; } = false;   // 滚轮切页方向反转
    // ── 快捷操作按钮（展开卡片底部一排）──
    // QuickActions = 全部可用操作的顺序；QuickActionsShown = 勾选显示的子集。
    public bool QuickActionsEnabled { get; set; } = true;
    public List<string> QuickActions { get; set; } = new()
    {
        "Lock", "Mute", "PlayPause", "Screenshot", "Settings",
        "Desktop", "TaskManager", "Calculator", "Sleep", "VolumeUp", "VolumeDown",
    };
    public List<string> QuickActionsShown { get; set; } = new() { "Lock", "Mute", "PlayPause", "Screenshot", "Settings" };
    // ── 来电提醒（微信/QQ 语音视频通话窗口检测；仅本机前台窗口，不联网）──
    public bool CallNotifyEnabled { get; set; } = true;
    public List<string> CallNotifyApps { get; set; } = new() { "Weixin", "WeChat", "QQ" };
    // -- 动效与性能（33 动效皮肤 / 37 低功耗模式）--
    public string AnimationStyle { get; set; } = "Spring";   // Spring | Soft | Elastic | Fade（动效皮肤）
    public int IslandAnimationDuration { get; set; } = 700;  // 展开/收起动画时长（毫秒，300~1400，越大越丝滑）
    public bool LowPowerMode { get; set; } = false;       // Low-power mode: cap animation at 60 FPS (opt-in; 120 FPS by default)

    // -- 全局快捷键（自定义组合键，格式如 Ctrl+Alt+I；35 全局快捷键大全）--
    public string HotkeyToggleVisible { get; set; } = "Ctrl+Alt+I";
    public string HotkeyPlayPause { get; set; } = "Ctrl+Alt+P";
    public string HotkeyNext { get; set; } = "Ctrl+Alt+Right";
    public string HotkeyPrev { get; set; } = "Ctrl+Alt+Left";
    public string HotkeyExpand { get; set; } = "Ctrl+Alt+Space";
    public int LowBatteryThreshold { get; set; } = 20;             // 低电量提醒阈值（%）
    public bool LowBatteryPersistentEnabled { get; set; } = true;   // 1.2.4 低电量常驻指示（右上角电量胶囊，常驻不反复弹通知）
    public bool ChargedNotifyEnabled { get; set; } = true;          // 充电完成提醒：连接电源且电量达到阈值时弹一次
    public int ChargedThreshold { get; set; } = 100;                // 充电完成提醒阈值（%）
    public bool DiskAlertEnabled { get; set; } = true;       // 磁盘剩余空间不足提醒
    public int DiskAlertThresholdGB { get; set; } = 10;      // 磁盘剩余空间提醒阈值（GB）
    public bool ShowWhenPaused { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;

    // ── Compact mode content ───────────────────────────────────
    public bool SingleLineMode { get; set; } = true;    // 单行模式：紧凑态所有组件一行显示（默认开启）
    public bool ShowLunarOnDate { get; set; } = true;      // 日期组件附加显示农历与节气

    // ── Expanded card sections（展开卡片里可独立开关的区块）──
    public bool ExpandedShowArtTitle { get; set; } = true;   // 大封面 + 歌名/歌手/专辑
    public bool ExpandedShowProgress { get; set; } = true;   // 进度条 + 时间
    public bool ExpandedShowControls { get; set; } = true;   // 控制按钮 + 音量
    public bool ExpandedShowLyrics { get; set; } = true;     // 歌词滚动区
    public string ExpandedCardStyle { get; set; } = "Classic"; // 展开卡片模板：Classic（经典小封面）| Hero（媒体大卡片）


    // ── Cider ──────────────────────────────────────────────────
    public bool CiderEnabled { get; set; } = true;
    public int CiderPort { get; set; } = 0;          // 0 = auto-detect (default 10767 then scan)
    public string CiderToken { get; set; } = string.Empty;

    // ── Lyrics ─────────────────────────────────────────────────
    // ── Lyrics ─────────────────────────────────────────────────
    public bool AmllTtmlEnabled { get; set; } = false;        // AMLL TTML 逐字歌词库（api.amll.dev，非官方；基于 LRC/TTML 更精确的逐字卡拉OK）
    public bool OnlineLyricsEnabled { get; set; } = true;    // 在线歌词（网易云非官方接口）；右键灵动岛可一键开关
    public string LyricsFolder { get; set; } = string.Empty; // extra .lrc folder; empty = auto (Music)
    public bool StandaloneLyricsWindow { get; set; } = false;
    public string LyricsPreferredSource { get; set; } = "Auto";  // 首选歌词来源：Auto | Local | Amll | Cider | Online（一键切换，未命中自动回退 Auto 优先级）
    public bool LyricsSourcePick { get; set; } = false;          // 在灵动岛歌词区显示来源切换按钮（一键切换歌词来源）
    public bool BilingualLyrics { get; set; } = true;   // 双语歌词：自动合并相邻时间戳的翻译行（可关闭）
    public Dictionary<string, double> LyricTimeOffsets { get; set; } = new();  // #4 歌词时间微调：每首歌的时间偏移（秒）
    public double LyricsWindowOpacity { get; set; } = 0.85;   // #5 独立歌词小窗不透明度（0.3~1.0）
    public bool LyricsWindowLocked { get; set; } = false;     // #5 锁定歌词小窗（锁定后不可拖动且鼠标穿透）
    // ── #5 歌词样式调节（灵动岛歌词区 + 独立歌词小窗）──
    public double LyricFontSize { get; set; } = 16;           // 普通歌词行字号（9~28）
    public double LyricCurrentFontSize { get; set; } = 21;    // 当前句歌词字号（12~36）
    public double LyricLineSpacing { get; set; } = 1.05;       // 歌词行间距倍率（0.8~2.0）
    public string LyricHighlightColor { get; set; } = "";     // 卡拉OK高亮色（#RRGGBB，留空跟随主题）
    public string LyricBaseColor { get; set; } = "";          // 普通歌词颜色（#RRGGBB，留空跟随主题）
    public double KaraokeSpeed { get; set; } = 1.0;           // 卡拉OK推进速度（0.5~2.0）


    // ── Volume ─────────────────────────────────────────────────
    public bool UseSystemVolume { get; set; } = true;   // for non-Cider sources, control system volume

    // ── Island size ────────────────────────────────────────────
    public double CompactWidth { get; set; } = 360;
    public double CompactHeight { get; set; } = 48;
    public double ExpandedWidth { get; set; } = 600;
    public double MaxExpandedHeight { get; set; } = 760;

    // 自动调整：按组件内容自适应尺寸（默认开启；手动拖动滑杆会自动关闭对应项）
    public bool CompactWidthAuto { get; set; } = true;
    public bool CompactHeightAuto { get; set; } = true;
    public bool ExpandedWidthAuto { get; set; } = true;
    public bool MaxExpandedHeightAuto { get; set; } = false;

    // ── 迷你播放器（独立小窗口，始终置顶，随媒体自动显示/隐藏）──
    public bool MiniPlayerEnabled { get; set; } = false;
    public double? MiniPlayerLeft { get; set; } = null; // null = 尚未拖动过，使用自动定位
    public double? MiniPlayerTop { get; set; } = null;

    // ── Dock（macOS 风格底部程序坞，交互参考 MacDock，MIT）──
    public bool DockEnabled { get; set; } = false;                      // 底部程序坞总开关（默认关闭）
    public bool DockAutoHide { get; set; } = false;                     // 自动隐藏：默认关闭（Dock 常驻显示）；开启后鼠标靠近屏幕底边再滑出
    public bool DockReserveSpace { get; set; } = true;                  // 保证应用窗口不被 Dock 覆盖：只为 Dock 实际显示的条带预留底部工作区
    public bool DockShowRunningApps { get; set; } = true;               // 未固定的运行中程序也显示在 Dock
    public double DockIconSize { get; set; } = DockLayoutMath.DefaultIconSize;                 // 图标边长（DIP）
    public double DockMagnification { get; set; } = DockLayoutMath.DefaultMagnification;       // 悬停最大放大倍率
    public double DockMagnificationRange { get; set; } = DockLayoutMath.DefaultRange;          // 放大影响范围（DIP）
    public double DockIconSpacing { get; set; } = DockLayoutMath.DefaultSpacing;               // 图标间距（DIP）
    public double DockBottomMargin { get; set; } = DockLayoutMath.DefaultBottomMargin;         // 距屏幕底边（DIP）
    public List<string> DockPinnedApps { get; set; } = DockAppInfo.CreateDefaultPinnedApps();  // 固定应用 exe 路径（有序）
    public bool DockShowRecents { get; set; } = true;                  // 显示最近使用（≤3 个，未固定且已退出）
    public List<string> DockRecentApps { get; set; } = new();          // 最近使用过的未固定应用（最新在前）
    public bool DockShowAppsEntry { get; set; } = true;                // 显示「应用」入口（应用库窗口）
    public bool DockShowDownloads { get; set; } = true;                // 显示下载文件夹入口
    public bool DockShowTrash { get; set; } = true;                    // 显示回收站入口
    public bool DockBadges { get; set; } = true;                       // 从窗口标题 (N) 解析并显示徽标
    public bool DockHideTaskbar { get; set; } = false;                 // Dock 显示时隐藏 Windows 任务栏（退出/关闭时恢复）

    // ── 顶部菜单栏（macOS 风格，参考 MacDock 的 MenuBar）──
    public bool MenuBarEnabled { get; set; } = false;                   // 顶部菜单栏总开关（默认关闭）
    public bool MenuBarTransparent { get; set; } = true;                 // 全透明：不画底板与玻璃（默认）
    public bool MenuBarShowClock { get; set; } = true;                  // 右侧显示时间
    public bool MenuBarShowDate { get; set; } = true;                   // 时间前显示日期
    public bool MenuBarShowBattery { get; set; } = true;                // 显示电量
    public bool MenuBarShowNetwork { get; set; } = true;                // 显示网络状态图标
    public bool MenuBarSolid { get; set; } = false;                     // 纯色背景（「全透明」关闭时生效）
    public double MenuBarHeight { get; set; } = 28;                     // 菜单栏高度（DIP，22~40）
    public double MenuBarOpacity { get; set; } = 0.72;                  // 菜单栏背景不透明度（0.2~1，「全透明」关闭时生效）


    // ── Idle widgets（无媒体时组件）──────────────────────────
    public bool ShowWidgetsWhenNoMedia { get; set; } = false; // 无媒体时显示组件（旧开关）
    public string WeatherCity { get; set; } = "";             // 天气城市（Open-Meteo，需联网）

    // ── 组件（灵动岛显示内容，Idle/Playing 可分别勾选）──
    public ComponentFlags Components { get; set; } = new();
    public string WidgetOrder { get; set; } = "Time,Weather"; // 组件摆放顺序（逗号分隔的键）
    // 展开后的功能页面：顺序 + 隐藏项（页面管理）
    public List<string> PageOrder { get; set; } = new() { "Music" };
    public List<string> HiddenPages { get; set; } = new();
    /// <summary>插件组件显隐（键=插件 ID；缺省时默认显示）。</summary>
    public Dictionary<string, PluginComponentFlags> PluginComponents { get; set; } = new();

    // ── 媒体程序选择与顺序（空列表 = 全部启用，按默认优先级）──
    public List<MediaAppEntry> MediaApps { get; set; } = new();
    // ── Notifications ──────────────────────────────────────────
    public bool BluetoothNotifyEnabled { get; set; } = true;    // 蓝牙设备连接/断开提示（默认开启）
    public bool DeviceNotifyEnabled { get; set; } = true;       // 外接设备（USB / U 盘 / 移动硬盘）连接/移除提示
    public bool NetworkNotifyEnabled { get; set; } = true;       // 断网/网络恢复提示
    public bool NotificationTakeoverEnabled { get; set; } = true; // 接管 Windows 通知（尽力而为）
    public int NotificationTimeoutSeconds { get; set; } = 6;      // 横幅显示时长
    public bool NotifyFoldEnabled { get; set; } = true;           // 通知折叠：同来源同标题只保留一条并累加数量
    public int NotificationQueueMax { get; set; } = 8;   // 通知队列最大深度：超过时自动丢弃最低优先级的旧通知
    public bool NotificationDebounce { get; set; } = true; // 通知去抖：同类型通知 2 秒内只显示最新一条

    // ── 上岛 API（其他软件推送信息到灵动岛）──
    public bool IslandApiEnabled { get; set; } = true;           // 启用本地上岛 API
    public int IslandApiPort { get; set; } = 9840;               // 本地监听端口
    public string IslandApiToken { get; set; } = "";             // 可选 Token（防局域网误连）
    public int IslandApiDefaultDuration { get; set; } = 30;      // 默认显示时长（秒），推送方可按条覆盖
    // ── 天气增强：逐小时 / 空气质量 / 日出日落 / 多城市 ──
    /// <summary>多城市列表（第一个为主城市；兼容旧的 WeatherCity 单城市字段）。</summary>
    public List<string> WeatherCities { get; set; } = new();
    public bool WeatherHourlyEnabled { get; set; } = true;
    public bool WeatherAirQualityEnabled { get; set; } = true;
    public bool WeatherAstroEnabled { get; set; } = true;

    /// <summary>设置页绑定的多城市文本（逗号/顿号/分号分隔，最多 8 个）；不写入 JSON，保存时拆分为 WeatherCities。</summary>
    [JsonIgnore]
    public string WeatherCitiesText
    {
        get => WeatherCities is { Count: > 0 } ? string.Join(", ", WeatherCities) : WeatherCity;
        set
        {
            WeatherCity = (value ?? string.Empty).Trim();
            WeatherCities = new List<string>(WeatherCityParser.Parse(value));
        }
    }

    // ── 集成：局域网配对 / Webhook / Home Assistant / MQTT ──
    public bool IslandApiAllowLan { get; set; } = false;      // 允许局域网设备访问（需配对）
    public string IslandApiLanToken { get; set; } = "";       // 本机主令牌（管理配对与设备）
    public string IslandApiPairingCode { get; set; } = "";    // 6 位一次性配对码
    public DateTime IslandApiPairingExpiresAt { get; set; } = DateTime.MinValue;
    public List<IslandPairedDevice> IslandApiPairedDevices { get; set; } = new();
    public bool WebhookEnabled { get; set; } = false;
    public string WebhookUrl { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
    public bool MqttEnabled { get; set; } = false;
    public string MqttHost { get; set; } = "";
    public int MqttPort { get; set; } = 1883;
    public string MqttUser { get; set; } = "";
    public string MqttPassword { get; set; } = "";
    public string MqttBaseTopic { get; set; } = "winislands";
    public bool HomeAssistantDiscoveryEnabled { get; set; } = true;


    // ── 主题市场 ──
    public string ThemeMarketUrl { get; set; } = "https://raw.githubusercontent.com/JudeKwong/WinIslands/main/themes/index.json";


    // ── 通知来源过滤（设置 → 通知）──
    public NotificationAppFilterMode NotificationAppFilterMode { get; set; } = NotificationAppFilterMode.All;
    /// <summary>应用显示名或 AppUserModelId 片段；大小写不敏感，支持包含匹配。</summary>
    public List<string> NotificationAppFilters { get; set; } = new();

    // ── 外观增强（主题预设 / 字体 / 字号 / 圆角 / 封面取色）──
    public string ThemePreset { get; set; } = "Daozai";   // 皮肤预设：Default | Ocean | Forest | Sunset | Neon | Mono | Grape | Sky | Rose | Amber | Lime | Teal | Lavender | Crimson | Midnight | Coffee | Sakura | Aurora | Custom
    public string ThemeTint { get; set; } = "";
    // 「Custom」自定义皮肤的背景色（#RRGGBB，留空跟随明暗默认底色）
    public string FontFamily { get; set; } = "Segoe UI";   // 界面字体
    public double FontScale { get; set; } = 1.0;           // 字号缩放 0.8 ~ 1.4
    public double CornerRadius { get; set; } = 33;         // 胶囊圆角 16 ~ 40
    public bool CoverTintBackground { get; set; } = true;  // 展开背景随专辑封面取色
    public bool WallpaperThemeColorEnabled { get; set; } = false; // 壁纸取色：从当前壁纸提取主色作为主题色（纯本地，不联网）
    public bool MarqueeTextEnabled { get; set; } = false; // 跑马灯：歌名/歌词超宽时自动横向滚动

    // ── 波纹可视化（媒体按钮左侧，随声音/播放波动）──
    public bool WaveVisualizerEnabled { get; set; } = false;
    public string WaveStyle { get; set; } = "Bars";   // 波纹样式：Bars | Spectrum | Ring | Particles
    public bool WaveSyncEnabled { get; set; } = false;     // 跟随音乐节奏：采集系统输出声音驱动波纹（默认关，避免常驻音频回环采集）
    public double WaveSensitivity { get; set; } = 1.0;     // 波纹灵敏度 0.2 ~ 3.0
    public double WaveHeight { get; set; } = 1.0;          // 波纹高度 0.4 ~ 1.6
    public bool NetCurveEnabled { get; set; } = true;      // 网络组件显示迷你曲线图（最近 32 秒）

    // ── 勿扰模式 ──
    public bool DoNotDisturbEnabled { get; set; } = false;   // 按时间段自动勿扰
    public bool DoNotDisturbManual { get; set; } = false;    // 手动开关勿扰
    public int DoNotDisturbStartHour { get; set; } = 22;
    public int DoNotDisturbEndHour { get; set; } = 8;
    public int DoNotDisturbStartMinute { get; set; } = 0;    // 定时勿扰开始分钟（0-55，步进 5）
    public int DoNotDisturbEndMinute { get; set; } = 0;      // 定时勿扰结束分钟（0-55，步进 5）
    public List<string> DnDAllowlist { get; set; } = new();   // 勿扰白名单：来源 exe/AppName（大小写不敏感），白名单内的来源仍弹横幅

    // ── 日历事件提醒（.ics 本地解析，默认关）──
    public bool CalendarEnabled { get; set; } = false;    // 总开关
    public string CalendarIcsPath { get; set; } = "";     // .ics 日历文件路径
    public int CalendarAdvanceMinutes { get; set; } = 10; // 提前提醒分钟
    // ── RSS 订阅 / 邮件提醒（默认关；仅用户开启后联网，不上报数据）──
    public bool RssNotifyEnabled { get; set; } = false;   // RSS 订阅总开关
    public string RssUrls { get; set; } = "";             // 逗号分隔的订阅地址（RSS 2.0 / Atom）
    public int RssIntervalMinutes { get; set; } = 15;     // 轮询间隔（分钟）
    public bool MailNotifyEnabled { get; set; } = false;  // 邮件提醒总开关（POP3）
    public string MailPop3Server { get; set; } = "";      // POP3 服务器
    public int MailPop3Port { get; set; } = 995;          // 端口（995 TLS / 110 明文）
    public bool MailUseSsl { get; set; } = true;          // 使用 SSL/TLS
    public string MailUser { get; set; } = "";            // 邮箱账号
    public string MailPassword { get; set; } = "";        // 密码/授权码（仅存本机配置）
    public int MailCheckMinutes { get; set; } = 5;        // 检查间隔（分钟）



    // ── 复制提示 ──
    public bool CopyToastEnabled { get; set; } = true;       // 复制文本时提示「已复制」
    public bool AutoUpdateCheck { get; set; } = false;
    public string UpdateChannel { get; set; } = "Stable";    // Stable | Beta（测试版同时接收预发布）          // 自动检查 GitHub 新版本（默认关，需联网）
    public int KeyIndicatorSeconds { get; set; } = 3;              // 键盘指示灯出现时长（秒）

    // ── 1.0.10 新增：临时上岛 / 合并胶囊 ──
    public bool VolumeTempIndicatorEnabled { get; set; } = true;   // 音量/静音临时上岛（调节音量后自动消失）
    public int VolumeTempIndicatorSeconds { get; set; } = 4;       // 音量指示显示时长（秒）
    public bool FileCopyNotifyEnabled { get; set; } = true;        // 文件复制/移动进行中上岛
    public bool DownloadProgressEnabled { get; set; } = false;     // 下载进行中上岛（默认关）
    public bool UsageMergeEnabled { get; set; } = false;           // 「使用中」合并胶囊（默认关）
    public List<string> UsageMergeItems { get; set; } = new() { "Mic", "Cam" }; // 参与合并的组件

    /// <summary>合并胶囊中是否包含麦克风（方便设置界面勾选绑定）。</summary>
    public bool UsageMergeMic
    {
        get => UsageMergeItems.Contains("Mic");
        set { if (value && !UsageMergeItems.Contains("Mic")) UsageMergeItems.Add("Mic"); else if (!value) UsageMergeItems.Remove("Mic"); }
    }

    /// <summary>合并胶囊中是否包含摄像头。</summary>
    public bool UsageMergeCam
    {
        get => UsageMergeItems.Contains("Cam");
        set { if (value && !UsageMergeItems.Contains("Cam")) UsageMergeItems.Add("Cam"); else if (!value) UsageMergeItems.Remove("Cam"); }
    }

    public string ActiveProfile { get; set; } = "Default";   // 当前配置档案名

    /// <summary>
    /// 配置版本 1 → 2：默认组件精简 + 轻量化。
    /// 仅在升级旧配置时执行一次；组件仍保持旧默认组合时才精简，用户手动改过的组合原样保留。
    /// </summary>
    internal static bool ApplyLeanDefaultsV2(AppSettings s)
    {
        if (s.Version >= 2) return false;

        if (s.Components is not null && LooksLikeLegacyComponentDefaults(s.Components))
        {
            var c = s.Components;
            c.DateWhenIdle = false;         // 空闲态只保留时间，减少常驻文字与布局刷新
        }

        // 音频回环采集（WASAPI）是旧默认里最重的后台项：仅在仍是旧默认组合时关闭。
        if (s.WaveVisualizerEnabled && s.WaveSyncEnabled)
        {
            s.WaveVisualizerEnabled = false;
            s.WaveSyncEnabled = false;
        }

        // AMLL 逐字歌词是额外的联网查询；核心在线歌词保持开启。
        if (s.AmllTtmlEnabled) s.AmllTtmlEnabled = false;

        // 轻量默认：动画帧率上限 60fps、简化动画。
        s.LowPowerMode = true;

        s.Version = 2;
        return true;
    }

    /// <summary>
    /// 配置版本 2 → 3：切换到经典黑视觉皮肤。
    /// 只迁移仍是旧默认值的项，用户手动改过的外观参数保持不变。
    /// </summary>
    internal static bool ApplyDaozaiDefaultsV3(AppSettings s)
    {
        if (s.Version >= 3) return false;

        if (string.Equals(s.ThemePreset, "Default", StringComparison.OrdinalIgnoreCase))
            s.ThemePreset = "Daozai";
        if (Math.Abs(s.Opacity - 0.92) < 0.001) s.Opacity = 1.0;
        if (Math.Abs(s.OffsetY - 8) < 0.001) s.OffsetY = 6;
        if (Math.Abs(s.CompactHeight - 72) < 0.001) s.CompactHeight = 48;
        if (Math.Abs(s.ExpandedWidth - 400) < 0.001) s.ExpandedWidth = 420;
        if (Math.Abs(s.CornerRadius - 28) < 0.001) s.CornerRadius = 33;
        // LiquidMusic 歌词：更接近参考项目的 16~21px 字号与行距
        if (Math.Abs(s.LyricFontSize - 13) < 0.001) s.LyricFontSize = 16;
        if (Math.Abs(s.LyricCurrentFontSize - 20) < 0.001) s.LyricCurrentFontSize = 21;
        if (Math.Abs(s.LyricLineSpacing - 1.0) < 0.001) s.LyricLineSpacing = 1.05;

        s.Version = 3;
        return true;
    }

    /// <summary>
    /// 配置版本 3 → 4：默认岛体改为参考项目的纯黑样式。
    /// 已选择 DaozaiLiquid 的用户也切回纯黑；其它自定义皮肤保持不变。
    /// </summary>
    internal static bool ApplyBlackDaozaiV4(AppSettings s)
    {
        if (s.Version >= 4) return false;
        if (string.Equals(s.ThemePreset, "DaozaiLiquid", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.ThemePreset, "Default", StringComparison.OrdinalIgnoreCase))
            s.ThemePreset = "Daozai";
        s.Version = 4;
        return true;
    }

    /// <summary>
    /// 配置版本 4 → 5：开启 Windows 通知中心读取，用于捕获 QQ 系统 Toast。
    /// 只读取与 QQ 应用标识匹配的 Toast；微信仍走任务栏闪烁。
    /// </summary>
    internal static bool ApplyNotificationAccessV5(AppSettings s)
    {
        if (s.Version >= 5) return false;
        if (!s.NotificationTakeoverEnabled) s.NotificationTakeoverEnabled = true;
        // 分页 UI 需要更大的展开画布，旧默认尺寸一并放大。
        if (Math.Abs(s.ExpandedWidth - 420) < 0.001) s.ExpandedWidth = 600;
        if (Math.Abs(s.MaxExpandedHeight - 384) < 0.001) s.MaxExpandedHeight = 760;
        // 旧版本默认自动测高只按紧凑内容算，会把新分页裁掉；默认改为固定大高度。
        if (s.MaxExpandedHeightAuto) s.MaxExpandedHeightAuto = false;
        s.Version = 5;
        return true;
    }

    /// <summary>
    /// 配置版本 5 → 6：精简功能集。移除待办、番茄钟、日程/节假日、剪贴板历史、
    /// 会议助手、截图/录屏提醒以及旧的显示规则，只保留音乐页与通知来源过滤。
    /// </summary>
    internal static bool ApplyFeatureCleanupV6(AppSettings s)
    {
        if (s.Version >= 6) return false;

        s.PageOrder = new List<string> { "Music" };
        s.HiddenPages = new List<string>();

        var removedWidgets = new[] { "Clipboard", "Todo", "Timer", "Schedule", "Holiday", "Meeting", "ScreenCap", "Recording" };
        s.WidgetOrder = string.Join(",", (s.WidgetOrder ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(k => !removedWidgets.Contains(k, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase));

        s.UsageMergeItems = (s.UsageMergeItems ?? new List<string>())
            .Where(k => !string.Equals(k, "Meeting", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(k, "Recording", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (s.ComponentIcons is not null)
            foreach (var key in removedWidgets) s.ComponentIcons.Remove(key);
        s.Version = 6;
        return true;
    }
    /// <summary>
    /// 配置版本 6 → 7：灵动岛本体（紧凑/展开）统一恢复纯黑，不再使用毛玻璃；
    /// 已经选过旧毛玻璃预设的配置一并迁回经典黑；3.2 起全部界面均为实色。
    /// </summary>
    internal static bool ApplyBlackIslandV7(AppSettings s)
    {
        if (s.Version >= 7) return false;
        if (string.Equals(s.ThemePreset, "DaozaiLiquid", StringComparison.OrdinalIgnoreCase))
            s.ThemePreset = "Daozai";
        s.Version = 7;
        return true;
    }

    /// <summary>
    /// 配置版本 7 → 8：新增首次启动引导。已有配置视为已完成引导，
    /// 避免老用户升级后被重新引导；全新安装仍会看到引导。
    /// </summary>
    internal static bool ApplyOnboardingV8(AppSettings s)
    {
        if (s.Version >= 8) return false;
        s.OnboardingCompleted = true;
        s.Version = 8;
        return true;
    }


    /// <summary>
    /// 配置版本 8 → 9：新增天气多城市、局域网配对、Webhook/MQTT、启动器增强、
    /// 主题市场与自适应性能字段；旧配置把 WeatherCity 迁入 WeatherCities。
    /// </summary>
    internal static bool ApplyIntegrationsV9(AppSettings s)
    {
        if (s.Version >= 9) return false;
        s.WeatherCities ??= new List<string>();
        if (s.WeatherCities.Count == 0 && !string.IsNullOrWhiteSpace(s.WeatherCity))
            s.WeatherCities.Add(s.WeatherCity.Trim());
        s.IslandApiPairedDevices ??= new List<IslandPairedDevice>();
        if (string.IsNullOrWhiteSpace(s.MqttBaseTopic)) s.MqttBaseTopic = "winislands";
        if (string.IsNullOrWhiteSpace(s.ThemeMarketUrl)) s.ThemeMarketUrl = "https://raw.githubusercontent.com/JudeKwong/WinIslands/main/themes/index.json";
        s.Version = 9;
        return true;
    }

    /// <summary>
    /// Settings version 9 -> 10: stop forcing the legacy lightweight profile.
    /// Earlier builds enabled low-power mode by default, which silently capped
    /// every animation at 60 FPS. High-refresh animation is now the default;
    /// users can still opt back into low-power mode from Settings.
    /// </summary>
    internal static bool ApplyHighRefreshDefaultsV10(AppSettings s)
    {
        if (s.Version >= 10) return false;
        s.LowPowerMode = false;
        s.Version = 10;
        return true;
    }

    /// <summary>
    /// Settings version 10 -> 11: the Dock is shown by default now (always visible).
    /// Older builds defaulted to auto-hide, so switch old configs once to the shown state;
    /// auto-hide can be re-enabled in Dock settings.
    /// </summary>
    internal static bool ApplyDockVisibleByDefaultV11(AppSettings s)
    {
        if (s.Version >= 11) return false;
        s.DockAutoHide = false;
        s.Version = 11;
        return true;
    }

    /// <summary>
    /// Settings version 11 -> 12: the Dock and the top menu bar are off by default now.
    /// Older configs had both enabled by default, so switch them off once; they can be enabled in Settings.
    /// </summary>
    internal static bool ApplyCompanionsOffByDefaultV12(AppSettings s)
    {
        if (s.Version >= 12) return false;
        s.DockEnabled = false;
        s.MenuBarEnabled = false;
        s.Version = 12;
        return true;
    }

    /// <summary>判定组件是否仍是 3.1.2 及以前的默认组合（用于安全迁移）。</summary>
    private static bool LooksLikeLegacyComponentDefaults(ComponentFlags c) =>
        c.TimeWhenIdle && !c.TimeWhenPlaying
        && !c.WeatherWhenIdle && !c.WeatherWhenPlaying
        && !c.CoverWhenIdle && c.CoverWhenPlaying
        && !c.TitleWhenIdle && c.TitleWhenPlaying
        && !c.ArtistWhenIdle && c.ArtistWhenPlaying
        && !c.LyricsWhenIdle && c.LyricsWhenPlaying
        && !c.ProgressWhenIdle && !c.ProgressWhenPlaying
        && c.DateWhenIdle && !c.DateWhenPlaying
        && !c.CpuWhenIdle && !c.CpuWhenPlaying
        && !c.RamWhenIdle && !c.RamWhenPlaying
        && !c.GpuWhenIdle && !c.GpuWhenPlaying
        && !c.MicWhenIdle && !c.MicWhenPlaying
        && !c.CamWhenIdle && !c.CamWhenPlaying
        && !c.NetWhenIdle && !c.NetWhenPlaying
        && !c.BatteryWhenIdle && !c.BatteryWhenPlaying
        && !c.VolumeWhenIdle && c.VolumeWhenPlaying
        && !c.CapsLockWhenIdle && !c.CapsLockWhenPlaying
        && !c.DiskWhenIdle && !c.DiskWhenPlaying
        && !c.InputMethodWhenIdle && !c.InputMethodWhenPlaying
        && !c.QuickTogglesWhenIdle && !c.QuickTogglesWhenPlaying;

    /// <summary>清除非法或非有限浮点值，避免 NaN / Infinity 写入 JSON 后导致设置窗口崩溃。</summary>
    public void NormalizeNonFiniteValues()
    {
        HoverExpandDelayMs = Math.Clamp(HoverExpandDelayMs, 0, 1500);
        HoverCollapseDelayMs = Math.Clamp(HoverCollapseDelayMs, 0, 2000);
        IslandManualLeft = NormalizeCoordinate(IslandManualLeft);
        IslandManualTop = NormalizeCoordinate(IslandManualTop);
        MiniPlayerLeft = NormalizeCoordinate(MiniPlayerLeft);
        MiniPlayerTop = NormalizeCoordinate(MiniPlayerTop);
        DockIconSize = DockLayoutMath.NormalizeIconSize(DockIconSize);
        DockMagnification = DockLayoutMath.NormalizeMagnification(DockMagnification);
        DockMagnificationRange = DockLayoutMath.NormalizeRange(DockMagnificationRange);
        DockIconSpacing = DockLayoutMath.NormalizeSpacing(DockIconSpacing);
        DockBottomMargin = DockLayoutMath.NormalizeBottomMargin(DockBottomMargin);
        DockPinnedApps ??= new List<string>();
        DockRecentApps ??= new List<string>();
        MenuBarHeight = double.IsFinite(MenuBarHeight) ? Math.Clamp(MenuBarHeight, 22.0, 40.0) : 28.0;
        MenuBarOpacity = double.IsFinite(MenuBarOpacity) ? Math.Clamp(MenuBarOpacity, 0.2, 1.0) : 0.72;
    }

    private static double? NormalizeCoordinate(double? value)
        => value is double d && double.IsFinite(d) ? d : null;

    /// <summary>恢复出厂默认值：保留界面语言，其余设置全部重置（引导视为已完成，避免再次弹出）。</summary>
    public void ResetToDefaults(string language)
    {
        var defaults = new AppSettings
        {
            Language = string.IsNullOrWhiteSpace(language) ? Language : language,
            OnboardingCompleted = true,
        };
        foreach (var prop in typeof(AppSettings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!prop.CanWrite || prop.GetIndexParameters().Length > 0) continue;
            prop.SetValue(this, prop.GetValue(defaults));
        }
    }

    public AppSettings Clone()
    {
        var c = (AppSettings)MemberwiseClone();
        c.PluginComponents = new Dictionary<string, PluginComponentFlags>(PluginComponents ?? new());
        c.NormalizeNonFiniteValues();
        c.DnDAllowlist = new List<string>(DnDAllowlist);
        c.UsageMergeItems = new List<string>(UsageMergeItems);
        c.QuickActions = new List<string>(QuickActions);
        c.QuickActionsShown = new List<string>(QuickActionsShown);
        c.CallNotifyApps = new List<string>(CallNotifyApps);
        c.MediaApps = new List<MediaAppEntry>(MediaApps);
        c.PageOrder = new List<string>(PageOrder ?? new());
        c.HiddenPages = new List<string>(HiddenPages ?? new());
        c.NotificationAppFilters = new List<string>(NotificationAppFilters ?? new());
        c.DockPinnedApps = new List<string>(DockPinnedApps ?? new());
        c.DockRecentApps = new List<string>(DockRecentApps ?? new());
        return c;
    }
}

/// <summary>Loads / saves <see cref="AppSettings"/> as JSON.</summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>设置窗口快照与持久化共用同一套安全序列化选项。</summary>
    public static string Serialize(AppSettings settings) => JsonSerializer.Serialize(settings, JsonOptions);

    private readonly object _gate = new();

    // 串行化落盘：Save 与 SaveAsync 可能交错（UI 防抖保存 + 后台线程保存），
    // 用同一个信号量保证"写临时文件 → 替换"成对执行，不会互相覆盖出半截文件。
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private AppSettings _settings;

    // UI subscribers (island, tray, settings window, view model) must be notified on the
    // thread that owns them. Settings can be mutated from background threads (HTTP API
    // pairing, MQTT commands, webhooks), so capture the creating context and marshal.
    private readonly SynchronizationContext? _notifyContext = SynchronizationContext.Current;

    public SettingsService()
    {
        AppPaths.EnsureDirectories();
        _settings = Load();
    }

    public AppSettings Current => _settings;

    public event EventHandler<AppSettings>? Changed;

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    // 兼容旧配置：补齐新增字段
                    loaded.Components ??= new ComponentFlags();
                    loaded.PluginComponents ??= new Dictionary<string, PluginComponentFlags>(StringComparer.OrdinalIgnoreCase);
                    loaded.PageOrder ??= new List<string> { "Music" };
                    loaded.HiddenPages ??= new List<string>();
                    loaded.NormalizeNonFiniteValues();
                    // 3.1.2beta3：默认组件精简 + 轻量化（仅 v1 旧配置迁移一次）
                    var migrated = AppSettings.ApplyLeanDefaultsV2(loaded);
                    // 3.1.2beta5：切换到经典黑视觉皮肤（仅旧默认外观迁移一次）
                    migrated |= AppSettings.ApplyDaozaiDefaultsV3(loaded);
                    // 3.1.2beta6：默认改为参考项目的纯黑岛体（旧玻璃皮肤仅保留迁移兼容）
                    migrated |= AppSettings.ApplyBlackDaozaiV4(loaded);
                    // 3.1.2beta8：开启 QQ 系统 Toast 捕获
                    migrated |= AppSettings.ApplyNotificationAccessV5(loaded);
                    // 3.1.6：精简功能集（通知页替代显示规则，移除待办/番茄/日程/剪贴板历史/会议/截图提醒）
                    migrated |= AppSettings.ApplyFeatureCleanupV6(loaded);
                    // 3.1.6beta2：灵动岛本体恢复纯黑；3.2 起全部界面移除玻璃
                    migrated |= AppSettings.ApplyBlackIslandV7(loaded);
                    // 3.1.7：首次启动引导（老配置自动视为已完成）
                    migrated |= AppSettings.ApplyOnboardingV8(loaded);
                    // 3.2：天气增强、局域网配对、Webhook/MQTT 与启动器/市场设置
                    migrated |= AppSettings.ApplyIntegrationsV9(loaded);
                    // 3.2.3-beta13: high-refresh defaults (120 FPS on hardware acceleration)
                    migrated |= AppSettings.ApplyHighRefreshDefaultsV10(loaded);
                    // 3.4.1-beta5: Dock 默认改为常驻显示（旧配置一次性迁移）
                    migrated |= AppSettings.ApplyDockVisibleByDefaultV11(loaded);
                    // 3.4.1: Dock 与顶部菜单栏默认关闭（旧配置一次性迁移）
                    migrated |= AppSettings.ApplyCompanionsOffByDefaultV12(loaded);
                    if (migrated)
                    {
                        AppLogger.Info("Settings migrated: lean components + Daozai black skin");
                        TryPersistMigrated(loaded);
                    }
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to read settings; using defaults", ex);
        }

        return new AppSettings();
    }

    /// <summary>迁移后立即落盘，避免每次启动重复迁移（写临时文件再替换，避免半截 JSON）。</summary>
    private static void TryPersistMigrated(AppSettings settings)
    {
        try
        {
            AppPaths.EnsureDirectories();
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, AppPaths.SettingsFile, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Persist migrated settings failed: {ex.Message}");
        }
    }

    public void Save()
    {
        // 锁顺序固定为"先 _writeGate 再 _gate"：写入严格按获取顺序执行，
        // 且快照总在真正落盘前生成，因此后写入的一定是更新的设置。
        _writeGate.Wait();
        try
        {
            string json;
            lock (_gate)
            {
                _settings.NormalizeNonFiniteValues();
                json = JsonSerializer.Serialize(_settings, JsonOptions);
            }
            WriteSettingsFile(json);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to save settings", ex);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <summary>
    /// 异步落盘：序列化仍在调用线程完成（毫秒级），真正的磁盘写入交给线程池。
    /// 设置窗口的防抖保存用它，避免在 UI 线程做同步文件 IO。
    /// </summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string json;
            lock (_gate)
            {
                _settings.NormalizeNonFiniteValues();
                json = JsonSerializer.Serialize(_settings, JsonOptions);
            }
            AppPaths.EnsureDirectories();
            var tmp = AppPaths.SettingsFile + ".tmp";
            await File.WriteAllTextAsync(tmp, json, cancellationToken).ConfigureAwait(false);
            File.Move(tmp, AppPaths.SettingsFile, overwrite: true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to save settings", ex);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private static void WriteSettingsFile(string json)
    {
        AppPaths.EnsureDirectories();
        var tmp = AppPaths.SettingsFile + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, AppPaths.SettingsFile, overwrite: true);
    }

    /// <summary>Replace settings with <paramref name="next"/> (e.g. from the settings UI), save and notify.</summary>
    public void Apply(AppSettings next, bool persist = true)
    {
        lock (_gate)
        {
            _settings = next;
        }
        // 落盘放到锁外，避免与 SaveAsync 形成锁顺序反转（_gate → _writeGate）。
        if (persist) Save();
        NotifyChanged();
    }

    public void Update(Action<AppSettings> mutate)
    {
        lock (_gate)
        {
            mutate(_settings);
        }
        Save();
        NotifyChanged();
    }

    /// <summary>
    /// Raise <see cref="Changed"/> on the UI thread when possible. Every subscriber today
    /// touches WPF objects, so a raw background-thread invoke would throw
    /// InvalidOperationException and abort the caller (e.g. the HTTP pairing response).
    /// A misbehaving handler must not break the thread that changed settings either,
    /// so each subscriber is isolated.
    /// </summary>
    private void NotifyChanged()
    {
        var settings = _settings;
        if (_notifyContext is not null && SynchronizationContext.Current != _notifyContext)
        {
            _notifyContext.Post(_ => RaiseChanged(settings), null);
            return;
        }
        RaiseChanged(settings);
    }

    private void RaiseChanged(AppSettings settings)
    {
        var handlers = Changed;
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((EventHandler<AppSettings>)handler)(this, settings);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Settings change handler failed", ex);
            }
        }
    }

    /// <summary>Export current settings as JSON text.</summary>
    public string Export() => Serialize(_settings);

    /// <summary>Import settings from JSON text after validation, migration and sanitizing.</summary>
    public bool TryImport(string json)
    {
        var analysis = SettingsImportService.Analyze(json);
        if (!analysis.Success)
        {
            AppLogger.Warn($"Import rejected: {analysis.Status} {analysis.Error}");
            return false;
        }
        return TryImport(analysis, out _);
    }

    /// <summary>Apply a previously analyzed import and keep a rollback copy of the old file.</summary>
    public bool TryImport(SettingsImportAnalysis analysis, out string? backupPath)
    {
        backupPath = null;
        if (!analysis.Success || analysis.Settings is null) return false;

        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                backupPath = CreateBackup(AppPaths.SettingsFile);
                if (backupPath is null)
                {
                    AppLogger.Warn("Import aborted: could not back up the current settings file");
                    return false;
                }
            }

            var next = analysis.Settings.Clone();
            next.Version = AppSettings.CurrentVersion;
            next.NormalizeNonFiniteValues();
            Apply(next);
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Import failed while applying settings: {ex.Message}");
            return false;
        }
    }

    private static string? CreateBackup(string sourcePath)
    {
        try
        {
            AppPaths.EnsureDirectories();
            Directory.CreateDirectory(AppPaths.SettingsBackupsDir);
            var name = "settings-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".json";
            var destination = Path.Combine(AppPaths.SettingsBackupsDir, name);
            File.Copy(sourcePath, destination, overwrite: false);

            foreach (var old in Directory.GetFiles(AppPaths.SettingsBackupsDir, "settings-*.json")
                         .OrderByDescending(File.GetLastWriteTimeUtc)
                         .Skip(10))
            {
                try { File.Delete(old); } catch { /* retention is best effort */ }
            }

            return destination;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Back up settings before import failed: {ex.Message}");
            return null;
        }
    }
}
