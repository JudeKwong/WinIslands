using System;
using System.Collections.Generic;

namespace WinIslands.Services;

/// <summary>一个控件对屏幕阅读器暴露的名称与帮助文本。</summary>
public readonly record struct AccessibleLabel(string Name, string? HelpText = null);

/// <summary>
/// 可访问名称目录：按控件 Name 提供稳定的中文朗读名称。
/// 只收录“用户能操作”的控件；纯装饰元素不进入目录，也就不会出现在 Tab 顺序里。
/// </summary>
public static class AccessibilityLabels
{
    public static IReadOnlyDictionary<string, AccessibleLabel> All { get; } =
        new Dictionary<string, AccessibleLabel>(StringComparer.Ordinal)
        {
            // —— 灵动岛 ——
            ["IslandBorder"] = new("灵动岛", "悬停展开，双击执行快捷动作，滚轮切换页面"),
            ["CollapseButton"] = new("收起灵动岛", "把展开的灵动岛恢复为紧凑形态"),
            ["ProgressSlider"] = new("播放进度", "左右方向键微调，Home 跳到开头，End 跳到结尾"),
            ["IslandPreviousButton"] = new("上一首"),
            ["IslandPlayPauseButton"] = new("播放或暂停"),
            ["IslandNextButton"] = new("下一首"),
            ["DismissPushButton"] = new("关闭通知"),
            ["PushInputBox"] = new("通知回复输入框"),
            ["PushSubmitButton"] = new("发送回复"),

            // —— 设置：通用 ——
            ["NavList"] = new("设置分类导航", "用上下方向键切换设置分类"),
            ["LangBox"] = new("界面语言"),
            ["ThemeBox"] = new("外观主题"),
            ["ThemePresetBox"] = new("主题皮肤"),
            ["ThemeMarketButton"] = new("打开主题市场"),
            ["AccentColorBox"] = new("强调色", "十六进制颜色，例如 #4C8DFF"),
            ["CornerRadiusSlider"] = new("岛体圆角", "单位像素，范围 16 到 40"),
            ["PosBox"] = new("灵动岛位置"),
            ["MonitorBox"] = new("显示器选择"),
            ["MonitorIndexBox"] = new("显示器索引", "从 0 开始，仅在指定显示器时生效"),
            ["LowPowerBox"] = new("低功耗模式", "降低进度与时钟刷新频率"),
            ["AutoLowPowerBox"] = new("使用电池时自动进入低功耗"),
            ["AutoRestartOnHangBox"] = new("界面卡死 30 秒后自动恢复重启"),
            ["ReduceMotionBox"] = new("减少动态效果", "忽略系统与自定义动画时长，立即完成展开收起"),
            ["ArtworkCacheLimitBox"] = new("专辑封面缓存上限", "单位 MB，0 表示不限制"),
            ["ExportSettingsButton"] = new("导出设置"),
            ["ImportSettingsButton"] = new("导入设置"),

            // —— 设置：媒体与动效 ——
            ["AnimBox"] = new("展开收起动画风格"),
            ["AnimDurSlider"] = new("动画时长", "单位毫秒，越大越柔和"),
            ["DoubleClickBox"] = new("双击灵动岛的动作"),
            ["HideNoMediaBox"] = new("没有媒体播放时隐藏灵动岛"),
            ["AlwaysVisibleBox"] = new("始终显示灵动岛"),
            ["HoverExpandBox"] = new("鼠标悬停自动展开"),
            ["HoverExpandDelayBox"] = new("悬停展开延迟", "单位毫秒"),
            ["HoverCollapseDelayBox"] = new("悬停收起延迟", "单位毫秒"),
            ["CiderEnabledBox"] = new("启用 Cider 集成"),
            ["CiderPortBox"] = new("Cider 端口"),
            ["CiderTokenBox"] = new("Cider 访问令牌"),

            // —— 设置：上岛 API ——
            ["ApiEnabledBox"] = new("启用上岛 API"),
            ["ApiPortBox"] = new("上岛 API 端口"),
            ["ApiDurationBox"] = new("上岛消息默认显示时长", "单位秒"),
            ["ApiTokenBox"] = new("上岛 API 令牌"),
            ["ApiLanBox"] = new("允许局域网设备访问"),
            ["ApiLanTokenBox"] = new("局域网配对令牌"),
            ["ButtonApiLanToken"] = new("生成新的局域网配对令牌"),
            ["ButtonPairCode"] = new("生成配对码"),
            ["PairedDevicesList"] = new("已配对设备列表"),
            ["ButtonRemoveDevice"] = new("移除选中的配对设备"),
            ["WebhookEnabledBox"] = new("启用 Webhook 推送"),
            ["WebhookUrlBox"] = new("Webhook 地址"),
            ["WebhookSecretBox"] = new("Webhook 签名密钥"),
            ["ButtonTestWebhook"] = new("测试 Webhook"),
            ["MqttEnabledBox"] = new("启用 MQTT"),
            ["MqttHostBox"] = new("MQTT 服务器地址"),
            ["MqttPortBox"] = new("MQTT 端口"),
            ["MqttUserBox"] = new("MQTT 用户名"),
            ["MqttPasswordBox"] = new("MQTT 密码"),
            ["MqttBaseTopicBox"] = new("MQTT 主题前缀"),
            ["HaDiscoveryBox"] = new("启用 Home Assistant 自动发现"),
            ["ButtonTestMqtt"] = new("测试 MQTT 连接"),

            // —— 设置：歌词 ——
            ["LyricsSourceBox"] = new("歌词来源"),
            ["AmllBox"] = new("启用逐字歌词"),
            ["OnlineLyricsBox"] = new("允许联网获取歌词"),
            ["LyricsFolderBox"] = new("本地歌词目录"),
            ["OpenLyricsEditorButton"] = new("打开歌词编辑器"),

            // —— 设置：通知 ——
            ["DndEnabledBox"] = new("启用勿扰时段"),
            ["DndManualBox"] = new("手动开启勿扰"),
            ["DndStartHourBox"] = new("勿扰开始小时"),
            ["DndStartMinuteBox"] = new("勿扰开始分钟"),
            ["DndEndHourBox"] = new("勿扰结束小时"),
            ["DndEndMinuteBox"] = new("勿扰结束分钟"),
            ["MacNotifyBox"] = new("镜像系统通知到灵动岛"),
            ["HistoryList"] = new("通知历史列表"),
            ["HistoryMarkReadButton"] = new("全部标记为已读"),
            ["HistoryClearButton"] = new("清空通知历史"),

            // —— 设置：组件 ——
            ["WeatherCityBox"] = new("天气城市"),
            ["WeatherIdleBox"] = new("空闲时显示天气"),
            ["WeatherPlayingBox"] = new("播放时显示天气"),
            ["WeatherHourlyBox"] = new("显示逐小时天气"),
            ["WeatherAirQualityBox"] = new("显示空气质量"),
            ["WeatherSunTimesBox"] = new("显示日出日落"),
            ["CpuIdleBox"] = new("CPU 使用率（空闲时显示）"),
            ["CpuPlayingBox"] = new("CPU 使用率（播放时显示）"),
            ["RamIdleBox"] = new("内存占用（空闲时显示）"),
            ["RamPlayingBox"] = new("内存占用（播放时显示）"),
            ["GpuIdleBox"] = new("GPU 使用率（空闲时显示）"),
            ["GpuPlayingBox"] = new("GPU 使用率（播放时显示）"),
            ["NetIdleBox"] = new("网络速度（空闲时显示）"),
            ["NetPlayingBox"] = new("网络速度（播放时显示）"),
            ["DiskIdleBox"] = new("磁盘剩余空间（空闲时显示）"),
            ["DiskPlayingBox"] = new("磁盘剩余空间（播放时显示）"),
            ["BatteryIdleBox"] = new("电池电量（空闲时显示）"),
            ["BatteryPlayingBox"] = new("电池电量（播放时显示）"),
            ["RefreshButton"] = new("刷新列表"),

            // —— 设置：插件 ——
            ["PluginsList"] = new("已安装插件列表"),
            ["PluginToggleButton"] = new("启用或停用选中的插件"),
            ["PluginRestartButton"] = new("重启选中的插件"),
            ["PluginExportButton"] = new("导出选中的插件"),
            ["PluginImportButton"] = new("导入插件包"),
            ["PluginMarketButton"] = new("打开插件市场"),
            ["PluginReloadButton"] = new("重新扫描插件"),
            ["PluginOpenFolderButton"] = new("打开插件目录"),

            // —— 设置：快捷键 ——
            ["HotkeysEnabledBox"] = new("启用全局快捷键"),
            ["HotkeyToggleBox"] = new("显示或隐藏的快捷键"),
            ["HotkeyPlayPauseBox"] = new("播放或暂停的快捷键"),
            ["HotkeyNextBox"] = new("下一首的快捷键"),
            ["HotkeyPrevBox"] = new("上一首的快捷键"),
            ["HotkeyExpandBox"] = new("展开或收起的快捷键"),
            ["QuickLauncherEnabledBox"] = new("启用快速启动器"),
            ["LauncherCalculatorBox"] = new("启动器支持算式求值"),
            ["LauncherUnitConvertBox"] = new("启动器支持单位换算"),
            ["LauncherClipboardBox"] = new("启动器支持搜索剪贴板"),
            ["LauncherWindowSwitchBox"] = new("启动器支持切换窗口"),
            ["HotkeyLauncherBox"] = new("快速启动器的快捷键"),

            // —— 设置：关于与更新 ——
            ["AutoUpdateBox"] = new("启动时检查新版本"),
            ["CheckUpdateButton"] = new("立即检查更新"),
            ["OpenReleasesButton"] = new("打开发布页"),
            ["DownloadUpdateButton"] = new("下载并安装更新", "按当前 CPU 架构选择安装包，下载后校验 SHA-256"),

            // —— 歌词编辑器 ——
            ["ImportButton"] = new("导入歌词文件"),
            ["SaveLrcButton"] = new("保存为 LRC"),
            ["SaveTtmlButton"] = new("保存为 TTML"),
            ["SaveTextButton"] = new("保存为纯文本"),
            ["SaveToFolderButton"] = new("保存到歌词目录"),
            ["SortButton"] = new("按时间排序"),
            ["FixButton"] = new("修复时间轴"),
            ["OpenFolderButton"] = new("打开歌词目录"),
            ["TitleBox"] = new("歌曲标题"),
            ["ArtistBox"] = new("歌手"),
            ["PositionSlider"] = new("播放位置"),
            ["PrevButton"] = new("上一句"),
            ["PlayPauseButton"] = new("播放或暂停"),
            ["NextButton"] = new("下一句"),
            ["AddLineButton"] = new("新增歌词行"),
            ["RemoveLineButton"] = new("删除歌词行"),
            ["LineList"] = new("歌词行列表"),
            ["LineTextBox"] = new("歌词文本"),
            ["LineStartBox"] = new("本行开始时间"),
            ["LineEndBox"] = new("本行结束时间"),
            ["StampLineStartButton"] = new("把当前播放位置设为本行开始"),
            ["StampLineEndButton"] = new("把当前播放位置设为本行结束"),
            ["SplitWordsButton"] = new("按字拆分"),
            ["EvenWordsButton"] = new("平均分配逐字时间"),
            ["ClearWordsButton"] = new("清除逐字时间"),
            ["WordList"] = new("逐字时间列表"),
            ["StampWordButton"] = new("把当前播放位置设为该字开始"),
            ["StampNextWordButton"] = new("把当前播放位置设为下一字开始"),
            ["SeekBackButton"] = new("后退一秒"),
            ["SeekForwardButton"] = new("前进一秒"),

            // —— 插件市场 / 主题市场 / 快速启动器 ——
            ["SearchBox"] = new("搜索"),
            ["MarketList"] = new("市场列表"),
            ["HomepageButton"] = new("打开项目主页"),
            ["InstallButton"] = new("安装选中的插件"),
            ["ApplyButton"] = new("应用选中的主题"),
            ["ResultList"] = new("启动器搜索结果"),
        };

    public static bool TryGet(string? controlName, out AccessibleLabel label)
    {
        if (string.IsNullOrEmpty(controlName)) { label = default; return false; }
        return All.TryGetValue(controlName, out label);
    }

    /// <summary>返回给定控件名中缺少朗读名称的那些，便于诊断和测试。</summary>
    public static IReadOnlyList<string> FindMissing(IEnumerable<string> controlNames)
    {
        var missing = new List<string>();
        foreach (var name in controlNames)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!All.ContainsKey(name)) missing.Add(name);
        }
        return missing;
    }
}

