using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace WinIslands.Mac.UI;

/// <summary>
/// 轻量中英文本地化：静态文案按原文对照替换，动态文案统一走 T()/F()。
/// 设置页之外暂不接管，避免与岛体实时文案冲突。
/// </summary>
public static class UiText
{
    private static string _language = "zh-CN";
    private static readonly ConditionalWeakTable<AvaloniaObject, string> Originals = new();

    private static readonly HashSet<string> DynamicTextNames = new(StringComparer.Ordinal)
    {
        "CornerRadiusLabel", "ImportStatusText", "AnimDurLabel", "ApiStatusText",
        "PairCodeText", "PairStatusText", "WebhookStatusText", "MqttStatusText",
        "HistoryCountText", "PluginStatusText", "AboutVersion", "UpdateStatusText",
    };

    /// <summary>英文对照表：键为界面上的中文原文。</summary>
    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["WinIslands 设置"] = "WinIslands Settings",
        ["设置"] = "Settings",
        ["通用"] = "General",
        ["媒体"] = "Media",
        ["上岛 API"] = "Island API",
        ["歌词"] = "Lyrics",
        ["通知"] = "Notifications",
        ["组件"] = "Widgets",
        ["插件"] = "Plugins",
        ["快捷键"] = "Shortcuts",
        ["关于"] = "About",
        ["语言"] = "Language",
        ["主题"] = "Theme",
        ["主题皮肤"] = "Theme skin",
        ["跟随系统"] = "Follow system",
        ["浅色"] = "Light",
        ["深色"] = "Dark",
        ["主题市场…"] = "Theme Market…",
        ["强调色（#RRGGBB）"] = "Accent color (#RRGGBB)",
        ["灵动岛位置"] = "Island position",
        ["顶部居中"] = "Top center",
        ["右上角"] = "Top right",
        ["显示器"] = "Display",
        ["所有显示器"] = "All displays",
        ["主显示器"] = "Main display",
        ["指定显示器索引"] = "Specific display index",
        ["显示器索引（0 开始，仅在“指定”时生效）"] = "Display index (0-based; only for “Specific”)",
        ["专辑封面磁盘缓存上限（MB，0 = 不限制）"] = "Artwork disk cache limit (MB, 0 = unlimited)",
        ["设置备份"] = "Settings backup",
        ["导出设置…"] = "Export settings…",
        ["导入设置…"] = "Import settings…",
        ["展开动画"] = "Expand animation",
        ["弹簧（默认）"] = "Spring (default)",
        ["柔和弹簧"] = "Soft spring",
        ["弹性回弹"] = "Elastic bounce",
        ["淡入淡出"] = "Fade",
        ["双击灵动岛动作"] = "Double-click island action",
        ["播放 / 暂停"] = "Play / Pause",
        ["打开设置"] = "Open Settings",
        ["显示 / 隐藏"] = "Show / Hide",
        ["展开 / 收起"] = "Expand / Collapse",
        ["无"] = "None",
        ["鼠标悬停自动展开"] = "Expand on hover",
        ["悬停展开延迟（毫秒，0-1500）"] = "Hover expand delay (ms, 0-1500)",
        ["移开后收起延迟（毫秒，0-2000）"] = "Collapse delay after leaving (ms, 0-2000)",
        ["无媒体时自动隐藏灵动岛"] = "Hide island when no media",
        ["常驻显示（无视媒体状态）"] = "Always show (ignore media state)",
        ["减少动态效果（忽略系统设置时也生效，展开收起立即完成）"] = "Reduce motion (applies even when the system setting is off; expand/collapse completes instantly)",
        ["低功耗模式（降低进度与时钟刷新频率）"] = "Low power mode (reduces progress and clock refresh rate)",
        ["使用电池时自动进入低功耗（pmset 检测，兼容 macOS 11）"] = "Automatically enter low power on battery (pmset, compatible with macOS 11)",
        ["界面卡死 30 秒后自动恢复重启（默认开启）"] = "Auto-recover and restart after 30 s UI freeze (on by default)",
        ["macOS 通过 AppleScript 读取 Music.app / Spotify；Cider 通过本地 HTTP API（零配置自动探测端口与 Token）。"] =
            "macOS reads Music.app / Spotify via AppleScript; Cider uses its local HTTP API (port and token auto-detected, no setup).",
        ["启用 Cider 集成"] = "Enable Cider integration",
        ["Cider API 端口（0 = 自动探测）"] = "Cider API port (0 = auto-detect)",
        ["Cider Token（留空自动从 Cider 配置读取）"] = "Cider Token (leave empty to read from Cider config)",
        ["本机回环 HTTP 接口（默认仅 127.0.0.1），第三方程序可推送灵动岛卡片。修改端口 / 开关后立即生效；Token 用于防误连。"] =
            "Loopback HTTP API (127.0.0.1 by default) for third-party apps to push island cards. Port and toggle changes take effect immediately; the token prevents accidental access.",
        ["启用上岛 API"] = "Enable Island API",
        ["监听端口"] = "Listen port",
        ["默认显示时长（秒）"] = "Default display duration (s)",
        ["访问 Token（可选）"] = "Access token (optional)",
        ["局域网与手机"] = "LAN & phones",
        ["允许局域网访问（手机 / 平板，需配对）"] = "Allow LAN access (phones / tablets; pairing required)",
        ["局域网主令牌（用于管理配对与已配对设备）"] = "LAN master token (manages pairing and paired devices)",
        ["生成 6 位配对码"] = "Generate 6-digit pairing code",
        ["生成"] = "Generate",
        ["已配对设备（选中后可移除）"] = "Paired devices (select to remove)",
        ["移除"] = "Remove",
        ["推送 / 状态变化时向指定 URL 发送 JSON（可选 HMAC-SHA256 签名）。"] =
            "POST JSON to a URL on pushes / state changes (optional HMAC-SHA256 signature).",
        ["启用 Webhook"] = "Enable Webhook",
        ["签名 Secret（可选）"] = "Signing secret (optional)",
        ["测试 Webhook"] = "Test Webhook",
        ["通过 MQTT 发布状态并接收命令；可自动发布 Home Assistant MQTT Discovery。纯托管实现，兼容 macOS 11+。"] =
            "Publish state and receive commands over MQTT; optionally publish Home Assistant MQTT Discovery. Fully managed, compatible with macOS 11+.",
        ["启用 MQTT"] = "Enable MQTT",
        ["发布 Home Assistant 自动发现（MQTT Discovery）"] = "Publish Home Assistant MQTT Discovery",
        ["测试 MQTT"] = "Test MQTT",
        ["首选来源（未命中自动回退）"] = "Preferred source (falls back automatically)",
        ["自动"] = "Auto",
        ["本地 .lrc 文件"] = "Local .lrc files",
        ["在线（网易云）"] = "Online (NetEase)",
        ["AMLL TTML（逐字）"] = "AMLL TTML (word-by-word)",
        ["启用 AMLL TTML 逐字歌词（api.amll.dev，非官方）"] = "Enable AMLL TTML word-by-word lyrics (api.amll.dev, unofficial)",
        ["启用在线歌词（网易云非官方接口）"] = "Enable online lyrics (unofficial NetEase Cloud Music API)",
        ["本地歌词文件夹（.lrc；留空使用默认位置）"] = "Local lyrics folder (.lrc; leave empty for default location)",
        ["逐字歌词编辑器"] = "Word-by-word lyrics editor",
        ["导入 LRC / TTML 或纯文本，逐行、逐字打轴，导出增强 LRC / TTML。兼容 macOS 11+。"] =
            "Import LRC / TTML or plain text, time lines and words, export enhanced LRC / TTML. Compatible with macOS 11+.",
        ["打开逐字歌词编辑器…"] = "Open word-by-word lyrics editor…",
        ["通知与勿扰"] = "Notifications & Do Not Disturb",
        ["手动开启勿扰（立即生效）"] = "Manually enable Do Not Disturb (immediate)",
        ["按时间段自动开启勿扰"] = "Automatically enable Do Not Disturb by schedule",
        ["开始（时）"] = "Start (hour)",
        ["开始（分）"] = "Start (min)",
        ["结束（时）"] = "End (hour)",
        ["结束（分）"] = "End (min)",
        ["勿扰期间新的推送卡片会暂缓显示，勿扰结束后自动补上；媒体控制不受影响。"] =
            "New push cards are held during Do Not Disturb and delivered afterwards; media controls are unaffected.",
        ["上岛推送同时发送 macOS 系统通知"] = "Also send macOS notifications for island pushes",
        ["系统通知使用 macOS 自带 osascript（兼容 macOS 11+），首次使用请在系统“通知”中允许。"] =
            "System notifications use macOS osascript (compatible with macOS 11+); allow them in System “Notifications” on first use.",
        ["通知历史（仅本次运行，最多 50 条；相同 Id 只更新不重复）"] = "Notification history (this session only, up to 50; same Id updates in place)",
        ["全部已读"] = "Mark all read",
        ["清空历史"] = "Clear history",
        ["暂无通知历史。上岛 API 推送后会出现在这里。"] = "No notification history yet. Island API pushes will appear here.",
        ["天气"] = "Weather",
        ["天气数据来自 Open-Meteo（免费、无需 API Key）。仅在填写城市并勾选下方开关时联网。"] =
            "Weather data from Open-Meteo (free, no API key). Network is used only when a city is set and a switch below is enabled.",
        ["城市（中文或英文；逗号 / 顿号 / 分号分隔，最多 8 个，按顺序轮播）"] =
            "Cities (Chinese or English; separated by comma / 、 / semicolon, up to 8, rotated in order)",
        ["空闲时显示天气"] = "Show weather when idle",
        ["播放时显示天气"] = "Show weather while playing",
        ["展开态显示逐小时预报"] = "Show hourly forecast when expanded",
        ["展开态显示 AQI / PM2.5"] = "Show AQI / PM2.5 when expanded",
        ["展开态显示日出 / 日落"] = "Show sunrise / sunset when expanded",
        ["空气质量与天文数据来自 Open-Meteo；单项失败不会影响当前天气显示。"] =
            "Air quality and astronomy data from Open-Meteo; a single failure does not affect current weather display.",
        ["系统状态"] = "System status",
        ["默认全部关闭，勾选后才会采样对应指标。电量与 GPU 会低频调用系统命令；低功耗模式下采样间隔翻倍。"] =
            "All off by default; metrics are sampled only when checked. Battery and GPU use low-frequency system commands; intervals double in low power mode.",
        ["空闲"] = "Idle",
        ["播放"] = "Playing",
        ["CPU 使用率"] = "CPU usage",
        ["内存占用"] = "Memory usage",
        ["GPU 使用率"] = "GPU usage",
        ["网络速度"] = "Network speed",
        ["磁盘剩余空间"] = "Disk free space",
        ["电池电量"] = "Battery level",
        ["全局快捷键"] = "Global shortcuts",
        ["启用全局快捷键（Carbon，无需辅助功能权限）"] = "Enable global shortcuts (Carbon; no accessibility permission required)",
        ["格式：Ctrl+Alt+P、Cmd+Shift+Space；支持 ⌘ ⌥ ⌃ ⇧。留空表示不注册。"] =
            "Format: Ctrl+Alt+P, Cmd+Shift+Space; supports ⌘ ⌥ ⌃ ⇧. Leave empty to disable.",
        ["上一首"] = "Previous track",
        ["下一首"] = "Next track",
        ["默认 Ctrl+Space 可能与输入法切换冲突；可改为 Cmd+Shift+L 等组合。"] =
            "Default Ctrl+Space may conflict with input method switching; use combos such as Cmd+Shift+L.",
        ["快速启动器"] = "Quick Launcher",
        ["启用快速启动器"] = "Enable Quick Launcher",
        ["启动器内置能力（全部在本机完成，不联网）"] = "Built-in launcher actions (all local, no network)",
        ["算式求值（如 1+1、sqrt(16)）"] = "Calculator (e.g. 1+1, sqrt(16))",
        ["单位换算（如 10 km to miles）"] = "Unit conversion (e.g. 10 km to miles)",
        ["搜索剪贴板文本（只读取本机剪贴板）"] = "Search clipboard text (local clipboard only)",
        ["切换已开窗口（读取窗口标题可能请求辅助功能权限）"] = "Switch open windows (reading window titles may request accessibility permission)",
        ["插件通过独立进程运行，主程序只读取 stdout 的 JSON 组件输出，不加载第三方代码。组件会显示在展开态底部的胶囊条。"] =
            "Plugins run in separate processes; the app only reads JSON component output from stdout and never loads third-party code. Components appear as capsules at the bottom of the expanded island.",
        ["导入插件包…"] = "Import plugin package…",
        ["打开插件目录"] = "Open plugin folder",
        ["插件市场…"] = "Plugin Market…",
        ["重新扫描"] = "Rescan",
        ["启用 / 停用"] = "Enable / Disable",
        ["重启"] = "Restart",
        ["导出…"] = "Export…",
        ["尚未发现插件。把插件文件夹放到插件目录，或点击“导入插件包…”。"] =
            "No plugins found. Put plugin folders in the plugin directory, or click “Import plugin package…”.",
        ["更新"] = "Updates",
        ["启动时检查 GitHub 新版本（默认关，需联网）"] = "Check GitHub for updates on launch (off by default; requires network)",
        ["立即检查更新"] = "Check for updates now",
        ["打开发布页"] = "Open releases page",
        ["下载并安装更新"] = "Download and install update",
        ["本地优先：无遥测、无默认联网；在线歌词/天气等均为可选开关。"] =
            "Local-first: no telemetry, no network by default; online lyrics/weather are opt-in.",
        ["开源许可：MIT License"] = "Open-source license: MIT License",
        ["WinIslands —— 一款现代化、多功能的灵动岛组件（macOS 版）"] = "WinIslands — a modern, multi-purpose Dynamic Island for macOS",
        ["媒体控制 · 逐字歌词 · 上岛 API · 菜单栏常驻"] = "Media controls · Word-by-word lyrics · Island API · Menu bar resident",
        // 主题预设
        ["默认（深色玻璃）"] = "Default (dark glass)",
        ["海洋"] = "Ocean",
        ["森林"] = "Forest",
        ["日落"] = "Sunset",
        ["霓虹"] = "Neon",
        ["单色"] = "Mono",
        ["葡萄"] = "Grape",
        ["天空"] = "Sky",
        ["玫瑰"] = "Rose",
        ["琥珀"] = "Amber",
        ["青柠"] = "Lime",
        ["青绿"] = "Teal",
        ["薰衣草"] = "Lavender",
        ["绯红"] = "Crimson",
        ["午夜"] = "Midnight",
        ["咖啡"] = "Coffee",
        ["樱花"] = "Sakura",
        ["极光"] = "Aurora",
        ["自定义"] = "Custom",
        // 动态文案格式
        ["共 {0} 条"] = "{0} items",
        ["岛体圆角：{0}"] = "Island corner radius: {0}",
        ["动画时长：{0}ms"] = "Animation duration: {0}ms",
        ["已导出：{0}"] = "Exported: {0}",
        ["导出失败：{0}"] = "Export failed: {0}",
        ["已导入：{0}"] = "Imported: {0}",
        ["导入失败：{0}"] = "Import failed: {0}",
        ["发现新版本 {0}，点击“打开发布页”下载。"] = "New version {0} available. Click “Open releases page” to download.",
        ["当前已是最新版本（{0}）。网络不可用时无法确认。"] = "You are on the latest version ({0}). Cannot confirm while offline.",
        ["正在下载更新… {0}%"] = "Downloading update… {0}%",
        ["剩余 {0} 秒"] = "{0}s remaining",
        ["{0} · 最近 {1}"] = "{0} · Last seen {1}",
        ["运行中：http://127.0.0.1:{0}（局域网已开启，但未找到可用地址）"] =
            "Running: http://127.0.0.1:{0} (LAN enabled, but no usable address found)",
        ["运行中：http://{0}:{1}（局域网）"] = "Running: http://{0}:{1} (LAN)",
        ["运行中：http://127.0.0.1:{0}"] = "Running: http://127.0.0.1:{0}",
        ["WinIslands {0}（macOS）"] = "WinIslands {0} (macOS)",
        // 状态与提示
        ["未运行"] = "Not running",
        ["运行中"] = "Running",
        ["已停止"] = "Stopped",
        ["已启用"] = "Enabled",
        ["已停用"] = "Disabled",
        ["请先选择一个插件。"] = "Select a plugin first.",
        ["重新扫描失败："] = "Rescan failed: ",
        ["操作失败：插件可能已被删除。"] = "Operation failed: the plugin may have been deleted.",
        ["已重启："] = "Restarted: ",
        ["重启失败："] = "Restart failed: ",
        ["无法读取所选文件路径。"] = "Cannot read the selected file path.",
        ["导入失败：插件包无效或校验不通过。"] = "Import failed: invalid plugin package or checksum mismatch.",
        ["无法读取保存路径。"] = "Cannot read the save path.",
        ["已导出："] = "Exported: ",
        ["导出失败。"] = "Export failed.",
        ["导出失败："] = "Export failed: ",
        ["打开目录失败："] = "Failed to open folder: ",
        ["无法打开主题市场："] = "Cannot open Theme Market: ",
        ["插件服务尚未就绪。"] = "Plugin service is not ready.",
        ["无法打开插件市场："] = "Cannot open Plugin Market: ",
        ["正在检查更新…"] = "Checking for updates…",
        ["发现新版本，已在岛内提示；也可点击“打开发布页”下载。"] =
            "A new version is available (shown in the island); you can also click “Open releases page” to download.",
        ["检查失败："] = "Check failed: ",
        ["正在下载更新…"] = "Downloading update…",
        ["下载失败："] = "Download failed: ",
        ["请先开启局域网访问"] = "Enable LAN access first",
        ["集成服务不可用"] = "Integration service unavailable",
        ["未启用 MQTT"] = "MQTT not enabled",
        ["MQTT 已连接"] = "MQTT connected",
        ["MQTT 重连中"] = "MQTT reconnecting",
        ["正在发送测试…"] = "Sending test…",
        ["成功："] = "Success: ",
        ["失败："] = "Failed: ",
        ["正在连接测试…"] = "Testing connection…",
        ["已停止（启用后立即生效）"] = "Stopped (changes take effect immediately)",
        ["导入失败：文件不是有效的 WinIslands 设置。"] = "Import failed: not a valid WinIslands settings file.",
        ["导出 WinIslands 设置"] = "Export WinIslands settings",
        ["导入 WinIslands 设置"] = "Import WinIslands settings",
        ["导入 WinIslands 插件包"] = "Import WinIslands plugin package",
        ["导出插件包"] = "Export plugin package",
        ["插件目录："] = "Plugin folder: ",
        ["未找到可用地址"] = "No usable address found",
        ["移动设备"] = "Mobile device",
    };

    public static string Language => _language;
    public static bool IsEnglish => _language.StartsWith("en", StringComparison.OrdinalIgnoreCase);

    /// <summary>切换语言；英文以外一律视作简体中文。</summary>
    public static void SetLanguage(string? language)
    {
        var normalized = !string.IsNullOrWhiteSpace(language) &&
                         language.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? "en-US"
            : "zh-CN";
        _language = normalized;
    }

    /// <summary>按原文取当前语言文案。</summary>
    public static string T(string zh) => IsEnglish && English.TryGetValue(zh, out var en) ? en : zh;

    /// <summary>格式化动态文案；找不到对照时保留中文格式。</summary>
    public static string F(string zhFormat, params object?[] args)
    {
        var format = IsEnglish && English.TryGetValue(zhFormat, out var en) ? en : zhFormat;
        return string.Format(format, args);
    }

    /// <summary>遍历窗口逻辑树，把静态文案替换为当前语言。</summary>
    public static void Apply(Visual root)
    {
        Translate(root);
        foreach (var child in root.GetLogicalDescendants())
            Translate(child);
    }

    private static void Translate(object? control)
    {
        switch (control)
        {
            case TextBlock tb:
                if (!string.IsNullOrEmpty(tb.Name) && DynamicTextNames.Contains(tb.Name)) return;
                if (!Originals.TryGetValue(tb, out var originalText))
                {
                    originalText = tb.Text ?? "";
                    Originals.Add(tb, originalText);
                }
                if (originalText.Length > 0) tb.Text = T(originalText);
                return;
            case TextBox tbx when tbx.Watermark is string watermark:
                if (!Originals.TryGetValue(tbx, out var originalWatermark))
                {
                    originalWatermark = watermark;
                    Originals.Add(tbx, originalWatermark);
                }
                tbx.Watermark = T(originalWatermark);
                return;
            case Window window when window.Title is string title:
                if (!Originals.TryGetValue(window, out var originalTitle))
                {
                    originalTitle = title;
                    Originals.Add(window, originalTitle);
                }
                window.Title = T(originalTitle);
                return;
            case ContentControl content when content.Content is string text:
                if (!Originals.TryGetValue(content, out var originalContent))
                {
                    originalContent = text;
                    Originals.Add(content, originalContent);
                }
                content.Content = T(originalContent);
                return;
        }
    }
}



