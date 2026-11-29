using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using WinIslands.Mac.Services;
using WinIslands.Services;

namespace WinIslands.Mac.UI;

/// <summary>灵动岛显示模式：推送卡片 > 媒体 > 空闲时钟。</summary>
public enum IslandMode { Idle, Media, Push }

/// <summary>
/// 灵动岛 ViewModel（macOS 版）：把媒体快照/歌词/上岛推送映射为可绑定状态，
/// 以 5Hz 插值播放位置（进度条与卡拉OK平滑推进），管理展开/收起与空闲时钟。
/// </summary>
public sealed class IslandViewModel : ObservableObject, IDisposable
{
    private readonly MacMediaCoordinator _coordinator;
    private readonly SettingsService _settings;
    private readonly MacPowerMonitor _powerMonitor = new();
    private readonly LyricsService _lyricsService;
    private readonly IslandApiServer? _api;
    private readonly SynchronizationContext? _sync;
    private readonly System.Timers.Timer _progressTimer; // 200ms：进度/歌词推进
    private readonly System.Timers.Timer _widgetTimer;   // 1s：时钟、推送过期、状态落盘
    private readonly System.Timers.Timer _seekDebounce;  // 220ms 单次：进度条拖动落点 seek
    private double _pendingSeekSeconds = -1;
    private readonly Stopwatch _interpClock = Stopwatch.StartNew();
    private int _tick;
    private int _disposed;

    // ── 系统状态组件（macOS 11+）─────────────────────────────
    private readonly MacSystemStatusService _systemStatus = new();
    private readonly ObservableCollection<SystemStatusChipView> _compactSystemChips = new();
    private readonly ObservableCollection<SystemStatusChipView> _expandedSystemChips = new();
    private MacSystemStatusSnapshot _systemSnapshot;
    private DateTime _systemAttemptUtc;
    private int _systemBusy;

    // ── 媒体状态 ─────────────────────────────────────────────
    private MediaSnapshot? _snapshot;
    private double _interpolatedPosition;
    private Bitmap? _artwork;
    private string _artworkPath = "";
    private string _trackTitle = "";
    private string _trackArtist = "";
    private bool _isPlaying;
    private bool _hasMedia;
    private string _positionText = "0:00";
    private string _durationText = "0:00";
    private double _progressValue;
    private bool _suppressSeek;

    // ── 歌词状态 ─────────────────────────────────────────────
    private LyricsResult _lyrics = LyricsResult.Empty;
    private string _lyricsKey = "";
    private int _lyricIndex = -1;
    private string _lyricText = "";
    private string _nextLyricText = "";
    private IReadOnlyList<TtmlWord>? _lyricWords;
    private double _karaokePosition;
    private readonly Dictionary<double, TtmlLine> _ttmlLineIndex = new();
    private double _lyricOffset;

    // ── 推送状态 ─────────────────────────────────────────────
    private readonly List<IslandPush> _pushes = new();
    // 已通知过的推送：Id -> 标题+副标题。心跳或进度回写同一 Id 时不再重复弹系统通知。
    private readonly Dictionary<string, string> _notifiedPushHeadlines = new(StringComparer.Ordinal);
    private IslandPush? _activePush;
    private string _pushInputValue = "";

    // ── 系统状态组件 ─────────────────────────────────────────

    private MacSystemStatusRequest BuildSystemStatusRequest()
    {
        var flags = _settings.Current.Components;
        return new MacSystemStatusRequest(
            _hasMedia ? flags.CpuWhenPlaying : flags.CpuWhenIdle,
            _hasMedia ? flags.RamWhenPlaying : flags.RamWhenIdle,
            _hasMedia ? flags.NetWhenPlaying : flags.NetWhenIdle,
            _hasMedia ? flags.DiskWhenPlaying : flags.DiskWhenIdle,
            _hasMedia ? flags.BatteryWhenPlaying : flags.BatteryWhenIdle,
            _hasMedia ? flags.GpuWhenPlaying : flags.GpuWhenIdle);
    }

    /// <summary>
    /// 后台采样系统指标，避免 Mach / pmset / ioreg 阻塞 UI 线程。
    /// 最频繁 2 秒一次；低电量模式翻倍，且只采当前真正启用的组件。
    /// </summary>
    private async Task RefreshSystemStatusAsync()
    {
        if (_disposed != 0 || !IslandVisible) return;
        var request = BuildSystemStatusRequest();
        if (!request.Cpu && !request.Memory && !request.Network && !request.Disk &&
            !request.Battery && !request.Gpu) return;

        var now = DateTime.UtcNow;
        var interval = TimeSpan.FromSeconds(_settings.Current.LowPowerMode ? 4 : 2);
        if (now - _systemAttemptUtc < interval) return;
        if (Interlocked.Exchange(ref _systemBusy, 1) == 1) return;
        _systemAttemptUtc = now;

        var lowPower = _settings.Current.LowPowerMode;
        try
        {
            var snapshot = await Task.Run(() => _systemStatus.Sample(request, lowPower)).ConfigureAwait(false);
            Raise(() =>
            {
                _systemSnapshot = snapshot;
                RebuildSystemStatusChips();
            });
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"System status sample failed: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _systemBusy, 0);
        }
    }

    /// <summary>按当前播放状态与组件开关重建状态胶囊，保证切换歌曲后立即使用正确的 Idle/Playing 列。</summary>
    private void RebuildSystemStatusChips()
    {
        var flags = _settings.Current.Components;
        var playing = _hasMedia;
        var chips = new List<SystemStatusChipView>();

        if (playing ? flags.CpuWhenPlaying : flags.CpuWhenIdle)
            chips.Add(SystemChip("cpu", "CPU",
                _systemSnapshot.CpuPercent is { } cpu ? $"{cpu:0}%" : "--",
                _systemSnapshot.CpuPercent is { } cpuValue ? $"{cpuValue:0}%" : "--",
                _systemSnapshot.CpuPercent is { } c ? $"CPU 使用率 {c:0.0}%" : "CPU 使用率：正在采样"));

        if (playing ? flags.RamWhenPlaying : flags.RamWhenIdle)
            chips.Add(SystemChip("ram", "MEM",
                _systemSnapshot.MemoryPercent is { } ram ? $"{ram:0}%" : "--",
                _systemSnapshot.MemoryPercent is { } ramValue ? $"{ramValue:0}%" : "--",
                MemoryTooltip()));

        if (playing ? flags.NetWhenPlaying : flags.NetWhenIdle)
        {
            var down = _systemSnapshot.NetworkDownBytesPerSecond;
            var up = _systemSnapshot.NetworkUpBytesPerSecond;
            var value = down is null || up is null
                ? "--"
                : $"↓{FormatRate(down.Value)} ↑{FormatRate(up.Value)}";
            var compact = down is null ? "--" : $"↓{FormatRate(down.Value)}";
            chips.Add(SystemChip("net", "NET", value, compact,
                down is null || up is null
                    ? "网络速度：正在采样"
                    : $"下载 {FormatRate(down.Value)}/s · 上传 {FormatRate(up.Value)}/s"));
        }

        if (playing ? flags.GpuWhenPlaying : flags.GpuWhenIdle)
            chips.Add(SystemChip("gpu", "GPU",
                _systemSnapshot.GpuPercent is { } gpu ? $"{gpu:0}%" : "--",
                _systemSnapshot.GpuPercent is { } gpuValue ? $"{gpuValue:0}%" : "--",
                _systemSnapshot.GpuPercent is { } g ? $"GPU 使用率 {g:0.0}%" : "GPU 使用率：当前 Mac 未提供或正在采样"));

        var showDisk = playing ? flags.DiskWhenPlaying : flags.DiskWhenIdle;
        if (showDisk && _systemSnapshot.DiskFreeBytes is { } diskFree)
        {
            var giB = diskFree / 1024d / 1024d / 1024d;
            var compact = giB >= 10 ? $"{giB:0}G" : $"{giB:0.0}G";
            var total = _systemSnapshot.DiskTotalBytes is { } t ? $" / {t / 1024d / 1024d / 1024d:0}G" : "";
            chips.Add(SystemChip("disk", "DISK", $"{compact} 可用{total}", compact, $"系统盘剩余空间 {giB:0.0} GB{total}"));
        }
        else if (showDisk)
        {
            chips.Add(SystemChip("disk", "DISK", "--", "--", "系统盘剩余空间：正在采样"));
        }

        if ((playing ? flags.BatteryWhenPlaying : flags.BatteryWhenIdle) && _systemSnapshot.BatteryPresent)
        {
            var battery = _systemSnapshot.BatteryPercent ?? 0;
            var value = _systemSnapshot.BatteryCharging ? $"{battery}% ⚡" : $"{battery}%";
            chips.Add(SystemChip("battery", "BAT", value, $"{battery}%",
                _systemSnapshot.BatteryCharging ? $"电量 {battery}%，正在充电" : $"电量 {battery}%"));
        }

        _expandedSystemChips.Clear();
        foreach (var chip in chips) _expandedSystemChips.Add(chip);

        // 紧凑态最多两枚，保持 300px 宽度下时钟与胶囊互不挤压；其余在展开态查看。
        _compactSystemChips.Clear();
        foreach (var chip in chips.Take(2)) _compactSystemChips.Add(chip);

        OnPropertyChanged(nameof(ShowCompactSystemChips));
        OnPropertyChanged(nameof(ShowExpandedSystemChips));
        OnPropertyChanged(nameof(ShowDateInCompact));
        OnPropertyChanged(nameof(ShowCompactWeather));
    }

    private static SystemStatusChipView SystemChip(string key, string label, string value,
        string compactValue, string toolTip)
        => new(key, label, value, compactValue, toolTip);

    private string MemoryTooltip()
    {
        if (_systemSnapshot.MemoryUsedBytes is not { } used ||
            _systemSnapshot.MemoryTotalBytes is not { } total || total <= 0)
            return "内存使用率：正在采样";
        var pct = _systemSnapshot.MemoryPercent ?? 0;
        return $"内存 {used / 1024d / 1024d / 1024d:0.0} GB / {total / 1024d / 1024d / 1024d:0.0} GB（{pct:0}%）";
    }

    private static string FormatRate(double bytesPerSecond)
    {
        var v = Math.Max(0, bytesPerSecond);
        if (v >= 1024d * 1024d * 1024d) return $"{v / 1024d / 1024d / 1024d:0.0}G";
        if (v >= 1024d * 1024d) return $"{v / 1024d / 1024d:0.0}M";
        if (v >= 1024d) return $"{v / 1024d:0}K";
        return $"{v:0}B";
    }

    // ── 插件组件 ─────────────────────────────────────────────
    private sealed record PluginChip(string PluginId, string Id, string Icon, string Text, string ToolTip,
        string ClickAction, string ClickValue, bool ShowWhenPlaying, bool ShowWhenIdle, int Order,
        Bitmap? Image = null, double? Progress = null, IBrush? AccentBrush = null);
    private readonly List<PluginChip> _pluginChips = new();
    private readonly ObservableCollection<PluginChipView> _pluginChipsView = new();
    private readonly ObservableCollection<PluginChipView> _compactPluginChipsView = new();

    // ── 天气 / 勿扰 / 节能 ───────────────────────────────────
    private readonly WeatherService _weather;
    private readonly MacSystemNotificationService _notifications;
    private readonly NotificationHistoryService _notificationHistory = new();
    private WeatherInfo? _weatherInfo;
    private IReadOnlyList<WeatherHourView> _weatherHours = Array.Empty<WeatherHourView>();
    private string _lastWeatherCity = "";
    private string _weatherCity = "";
    private IReadOnlyList<string> _weatherCities = Array.Empty<string>();
    private int _weatherCityIndex;
    private DateTime _weatherAttemptUtc;
    private int _weatherBusy;
    private bool _dndActive;

    // ── 空闲/时钟 ────────────────────────────────────────────
    private string _clockText = DateTime.Now.ToString("HH:mm");
    private string _dateText = "";

    // ── 播放状态恢复 ─────────────────────────────────────────
    private string? _restoredTrackKey;
    private double _restoredPosition;
    private bool _restoreApplied;
    private string _currentTrackKey = "";

    private bool _isExpanded;
    private bool _islandVisible = true;
    private string _lastPreferredSource = "Auto";
    private bool _lastAmll = true;
    private bool _lastOnline = true;

    public IslandViewModel(MacMediaCoordinator coordinator, SettingsService settings,
        LyricsService lyricsService, IslandApiServer? api = null, SynchronizationContext? syncContext = null,
        WeatherService? weatherService = null)
    {
        _coordinator = coordinator;
        _settings = settings;
        _lyricsService = lyricsService;
        _api = api;
        _sync = syncContext;
        _weather = weatherService ?? new WeatherService();
        _notifications = new MacSystemNotificationService(settings);
        _lastWeatherCity = settings.Current.WeatherCity?.Trim() ?? "";

        PlayPauseCommand = new AsyncRelayCommand(_ => _coordinator.TogglePlayPauseAsync());
        NextCommand = new AsyncRelayCommand(_ => _coordinator.NextAsync());
        PreviousCommand = new AsyncRelayCommand(_ => _coordinator.PreviousAsync());
        ToggleExpandCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        OpenSettingsCommand = new RelayCommand(() => OpenSettingsRequested?.Invoke(this, EventArgs.Empty));
        QuitCommand = new RelayCommand(() => QuitRequested?.Invoke(this, EventArgs.Empty));
        DismissPushCommand = new RelayCommand(() =>
        {
            if (_activePush is not null) DismissPush(_activePush.Id);
        });
        PushButtonCommand = new RelayCommand(p =>
        {
            if (p is IslandPushButtonView v && v.Source is { } src && _activePush is not null)
                HandlePushAction(_activePush, src.Action, src.Value, src.Label);
        });
        PluginChipCommand = new RelayCommand(p =>
        {
            if (p is PluginChipView chip) HandlePluginChipAction(chip);
        });
        PushClickCommand = new RelayCommand(() =>
        {
            if (_activePush?.Click is { } click) HandlePushAction(_activePush, click.Action, click.Value, "click");
        });
        SubmitPushInputCommand = new RelayCommand(() =>
        {
            if (_activePush is null) return;
            var input = _activePush.Input;
            var value = PushInputValue ?? "";
            PushInputValue = "";
            HandlePushAction(_activePush, input?.Action ?? "notify", value, "input");
        });
        ToggleDndCommand = new RelayCommand(() =>
            _settings.Update(s => s.DoNotDisturbManual = !s.DoNotDisturbManual));
        MarkHistoryReadCommand = new RelayCommand(() => _notificationHistory.MarkAllRead());
        ClearHistoryCommand = new RelayCommand(() => _notificationHistory.Clear());

        _coordinator.SnapshotChanged += OnSnapshotChanged;
        _coordinator.MediaEnded += OnMediaEnded;
        if (_api is not null)
        {
            _api.PushReceived += OnPushReceived;
            _api.PushRemoved += OnPushRemoved;
        }
        _settings.Changed += OnSettingsChanged;
        _lastPreferredSource = settings.Current.LyricsPreferredSource;
        _lastAmll = settings.Current.AmllTtmlEnabled;
        _lastOnline = settings.Current.OnlineLyricsEnabled;

        // 恢复上次退出时的播放位置（同一曲目再次播放时跳回）
        var restored = PlaybackStateStore.Load();
        if (restored is not null)
        {
            _restoredTrackKey = restored.TrackKey;
            _restoredPosition = restored.PositionSeconds;
        }

        UpdateDateText();
        RefreshIdleWidgets();

        _progressTimer = new System.Timers.Timer(200) { AutoReset = true };
        _progressTimer.Elapsed += (_, _) => Raise(ProgressTick);
        // 仅在播放中启动；暂停/空闲时完全停表，静态岛不再每 200ms 唤醒 UI。

        _widgetTimer = new System.Timers.Timer(1000) { AutoReset = true };
        _widgetTimer.Elapsed += (_, _) => Raise(WidgetTick);
        _widgetTimer.Start();

        ApplyPowerSettings();
        _powerMonitor.Changed += OnPowerSourceChanged;
        _powerMonitor.Start();
        RefreshDnd(force: true);
        _ = RefreshWeatherAsync(force: true);

        // 拖动进度条防抖：Mac 每次 seek 都要新起 osascript 进程，按最后落点单次执行
        _seekDebounce = new System.Timers.Timer(220) { AutoReset = false };
        _seekDebounce.Elapsed += (_, _) =>
        {
            var t = _pendingSeekSeconds;
            _pendingSeekSeconds = -1;
            if (t >= 0) _ = _coordinator.SeekAsync(t);
        };

        if (_coordinator.Current is { } cur) ApplySnapshot(cur, force: true);
    }

    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? QuitRequested;

    // ── 命令 ─────────────────────────────────────────────────

    public AsyncRelayCommand PlayPauseCommand { get; }
    public AsyncRelayCommand NextCommand { get; }
    public AsyncRelayCommand PreviousCommand { get; }
    public RelayCommand ToggleExpandCommand { get; }
    /// <summary>本次运行内的通知历史（最多 50 条，心跳按 Id 更新不重复）。</summary>
    public NotificationHistoryService NotificationHistory => _notificationHistory;
    public RelayCommand MarkHistoryReadCommand { get; }
    public RelayCommand ClearHistoryCommand { get; }
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand QuitCommand { get; }
    public RelayCommand DismissPushCommand { get; }
    public RelayCommand PushButtonCommand { get; }
    public RelayCommand PushClickCommand { get; }
    public RelayCommand PluginChipCommand { get; }
    public RelayCommand SubmitPushInputCommand { get; }
    public RelayCommand ToggleDndCommand { get; }

    // ── 绑定属性 ─────────────────────────────────────────────

    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (Set(ref _isExpanded, value)) OnPropertyChanged(nameof(ExpandToggleGlyph)); }
    }

    public string ExpandToggleGlyph => IsExpanded ? "\u2303" : "\u2304";

    /// <summary>岛是否应显示（无媒体且无推送时按设置隐藏）。</summary>
    public bool IslandVisible
    {
        get => _islandVisible;
        private set => Set(ref _islandVisible, value);
    }

    public IslandMode Mode =>
        _activePush is not null ? IslandMode.Push : (_hasMedia ? IslandMode.Media : IslandMode.Idle);

    public bool HasMedia => _hasMedia;
    public bool IsPlaying => _isPlaying;
    public bool IsPaused => _hasMedia && !_isPlaying;
    public string TrackTitle => _trackTitle;
    public string TrackArtist => _trackArtist;
    public Bitmap? Artwork => _artwork;
    public string ClockText => _clockText;
    public string DateText => _dateText;

    /// <summary>插件贡献的组件（展开态底部的胶囊条）。为空时不占位。</summary>
    public ObservableCollection<PluginChipView> PluginChips => _pluginChipsView;
    public bool ShowPluginChips => _pluginChipsView.Count > 0;

    /// <summary>展开态插件条实际占用的行数（每行两枚），用于窗口高度计算。</summary>
    public int PluginChipRows => _pluginChipsView.Count == 0 ? 0 : Math.Min(2, (_pluginChipsView.Count + 1) / 2);

    /// <summary>紧凑态只放一枚插件胶囊；多出的组件合并成 +N，展开态可查看全部。</summary>
    public ObservableCollection<PluginChipView> CompactPluginChips => _compactPluginChipsView;
    public bool ShowCompactPluginChips => _compactPluginChipsView.Count > 0;

    /// <summary>紧凑态最多显示 2 个系统状态胶囊；展开态显示全部。</summary>
    public ObservableCollection<SystemStatusChipView> CompactSystemChips => _compactSystemChips;
    public ObservableCollection<SystemStatusChipView> ExpandedSystemChips => _expandedSystemChips;
    public bool ShowCompactSystemChips => _compactSystemChips.Count > 0;
    public bool ShowExpandedSystemChips => _expandedSystemChips.Count > 0;
    // 300px 紧凑区里日期/天气与插件胶囊互斥，避免文字和按钮叠在一起。
    public bool ShowDateInCompact => !ShowCompactSystemChips && !ShowCompactPluginChips;
    public bool ShowCompactWeather => ShowWeather && !ShowCompactSystemChips && !ShowCompactPluginChips;

    /// <summary>当前是否显示天气组件（遵循“空闲/播放”两列开关）。</summary>
    public bool ShowWeather
    {
        get
        {
            if (_weatherInfo is null) return false;
            var flags = _settings.Current.Components;
            return _hasMedia ? flags.WeatherWhenPlaying : flags.WeatherWhenIdle;
        }
    }

    public string WeatherText => _weatherInfo is null
        ? ""
        : WeatherGlyph.Emoji(_weatherInfo.Code) + " " + Math.Round(_weatherInfo.Temperature) + "°";

    public string WeatherDetail
    {
        get
        {
            if (_weatherInfo is null) return "";
            var city = !string.IsNullOrWhiteSpace(_weatherInfo.City)
                ? _weatherInfo.City!
                : (_weatherCities.Count > 1 && !string.IsNullOrWhiteSpace(_weatherCity) ? _weatherCity : "");
            var prefix = string.IsNullOrWhiteSpace(city) ? "" : city + " · ";
            return prefix
                + WeatherGlyph.Describe(_weatherInfo.Code)
                + " · 体感 " + Math.Round(_weatherInfo.FeelsLike) + "°"
                + " · 最高 " + Math.Round(_weatherInfo.High) + "° / 最低 " + Math.Round(_weatherInfo.Low) + "°";
        }
    }

    /// <summary>展开态逐小时预报（从当前小时起最多 7 格）。</summary>
    public IReadOnlyList<WeatherHourView> WeatherHours => _weatherHours;

    public bool ShowWeatherHourly
        => ShowWeather && _settings.Current.WeatherShowHourly && _weatherHours.Count > 0;

    public bool ShowWeatherAirQuality
        => ShowWeather && _settings.Current.WeatherShowAirQuality && _weatherInfo is not null
           && (_weatherInfo.AirQualityIndex is not null || _weatherInfo.Pm25 is not null);

    public bool ShowWeatherSunTimes
        => ShowWeather && _settings.Current.WeatherShowSunTimes && _weatherInfo is not null
           && (!string.IsNullOrWhiteSpace(_weatherInfo.Sunrise) || !string.IsNullOrWhiteSpace(_weatherInfo.Sunset));

    public string WeatherAirText
    {
        get
        {
            if (_weatherInfo is null) return "";
            var parts = new List<string>();
            if (_weatherInfo.AirQualityIndex is { } aqi)
                parts.Add("AQI " + aqi + " " + AirQualityLabel(aqi));
            if (_weatherInfo.Pm25 is { } pm)
                parts.Add("PM2.5 " + pm.ToString("0.0", CultureInfo.InvariantCulture) + " μg/m³");
            return string.Join(" · ", parts);
        }
    }

    public string WeatherSunText
    {
        get
        {
            if (_weatherInfo is null) return "";
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(_weatherInfo.Sunrise))
                parts.Add("日出 " + FormatClock(_weatherInfo.Sunrise!));
            if (!string.IsNullOrWhiteSpace(_weatherInfo.Sunset))
                parts.Add("日落 " + FormatClock(_weatherInfo.Sunset!));
            return string.Join(" · ", parts);
        }
    }

    public bool DndActive => _dndActive;
    public string DndText => "勿扰";

    public string PositionText { get => _positionText; private set => Set(ref _positionText, value); }
    public string DurationText { get => _durationText; private set => Set(ref _durationText, value); }

    /// <summary>进度 0..1（进度条绑定；用户拖动后立即 seek）。</summary>
    public double ProgressValue
    {
        get => _progressValue;
        set
        {
            if (!Set(ref _progressValue, value)) return;
            if (_suppressSeek) return;
            var dur = _snapshot?.DurationSeconds ?? 0;
            if (dur <= 0) return;
            _pendingSeekSeconds = Math.Clamp(value, 0, 1) * dur;
            _seekDebounce.Stop();
            _seekDebounce.Start();
        }
    }

    public string LyricText { get => _lyricText; private set => Set(ref _lyricText, value); }
    public string NextLyricText { get => _nextLyricText; private set => Set(ref _nextLyricText, value); }
    public bool HasLyrics => _lyricText.Length > 0;
    public IReadOnlyList<TtmlWord>? LyricWords { get => _lyricWords; private set => Set(ref _lyricWords, value); }
    public double KaraokePosition { get => _karaokePosition; private set => Set(ref _karaokePosition, value); }
    /// <summary>无逐字时间轴时的整行均分高亮比例 0..1。</summary>
    public double LineHighlightFraction { get => _lineHighlightFraction; private set => Set(ref _lineHighlightFraction, value); }
    private double _lineHighlightFraction;
    private double _lineStartSec;
    private double _lineEndSec;
    /// <summary>歌词来源说明（调试/设置页显示）。</summary>
    public string LyricsSourceLabel => _lyrics.Source switch
    {
        LyricsSourceKind.LocalFile => "本地歌词",
        LyricsSourceKind.AmllTtml => "AMLL TTML",
        LyricsSourceKind.Cider => "Cider",
        LyricsSourceKind.Online => "在线歌词",
        _ => "严重污染",
    };

    // 推送卡片
    public bool HasPush => _activePush is not null;
    public string PushTitle => _activePush?.Title ?? "";
    public string PushSubtitle => _activePush?.Subtitle ?? "";
    public bool PushSubtitleVisible => PushSubtitle.Length > 0;
    public string PushBody => _activePush?.Body ?? "";
    public bool PushBodyVisible => PushBody.Length > 0;
    public string PushIcon => NormalizeIcon(_activePush?.Icon ?? "");
    public bool PushProgressVisible => _activePush?.EffectiveProgress is not null;
    public double PushProgress => _activePush?.EffectiveProgress ?? 0;
    public string PushAccent => _activePush?.Accent ?? "";
    public IBrush PushAccentBrush => ResolveAccent(_activePush);
    public bool PushImageVisible => !string.IsNullOrEmpty(_activePush?.Image);
    public Bitmap? PushImage => _pushImage;
    private Bitmap? _pushImage;
    public ObservableCollection<IslandPushButtonView> PushButtons { get; } = new();
    public bool PushButtonsVisible => PushButtons.Count > 0;
    public bool PushInputVisible => _activePush?.Input is not null;
    public string PushInputPlaceholder => _activePush?.Input?.Placeholder ?? "输入…";
    public string PushSubmitLabel
    {
        get
        {
            var label = _activePush?.Input?.SubmitLabel ?? "";
            return string.IsNullOrWhiteSpace(label) ? "提交" : label;
        }
    }
    public string PushInputValue
    {
        get => _pushInputValue;
        set => Set(ref _pushInputValue, value);
    }

    /// <summary>徽标色（类型默认色，可被 accent 覆盖）。</summary>
    public IBrush TypedAccentBrush => ResolveAccent(_activePush, forText: true);

    // ── 媒体流 ───────────────────────────────────────────────

    /// <summary>滚轮音量微调（仅当前来源支持音量时生效）。</summary>
    public async Task AdjustVolumeAsync(double delta)
    {
        if (_snapshot is null || !_snapshot.HasVolumeControl) return;
        var target = Math.Clamp((_snapshot.Volume ?? 0) + delta, 0, 1);
        await _coordinator.SetVolumeAsync(target);
    }

    private void OnSnapshotChanged(object? sender, MediaSnapshot snapshot) => Raise(() => ApplySnapshot(snapshot, force: false));

    private void OnMediaEnded(object? sender, EventArgs e) => Raise(() =>
    {
        _snapshot = null;
        Set(ref _hasMedia, false, nameof(HasMedia));
        Set(ref _isPlaying, false, nameof(IsPlaying));
        UpdateProgressTimer();
        _interpolatedPosition = 0;
        SetArtwork("");
        Set(ref _trackTitle, "", nameof(TrackTitle));
        Set(ref _trackArtist, "", nameof(TrackArtist));
        ClearLyrics();
        RaiseMode();
        RefreshIdleWidgets();
        RefreshPluginChips();
        RebuildSystemStatusChips();
    });

    private void ApplySnapshot(MediaSnapshot snapshot, bool force)
    {
        var trackChanged = _currentTrackKey != TrackKeyOf(snapshot.Track) || _snapshot?.Track != snapshot.Track;
        _snapshot = snapshot;
        Set(ref _hasMedia, true, nameof(HasMedia));
        Set(ref _isPlaying, snapshot.Status == PlaybackStatus.Playing, nameof(IsPlaying));
        OnPropertyChanged(nameof(IsPaused));
        UpdateProgressTimer();

        // 每次快照都重置插值基准：两次快照之间由 200ms 定时器按墙钟连续推进
        _interpolatedPosition = snapshot.PositionSeconds;
        _interpClock.Restart();

        Set(ref _trackTitle, snapshot.Track.Title, nameof(TrackTitle));
        Set(ref _trackArtist, snapshot.Track.Artist, nameof(TrackArtist));

        // 封面（同路径不重复解码）
        SetArtwork(snapshot.Track.HasArtwork ? snapshot.Track.ArtworkPath : "");

        if (trackChanged || force)
        {
            _currentTrackKey = TrackKeyOf(snapshot.Track);
            _restoreApplied = false;
            _lyricIndex = -1;
            _ = LoadLyricsAsync(snapshot);
            TryRestorePlayback(snapshot);
        }

        UpdateProgressText();
        UpdateLyricLine(_interpolatedPosition);
        RaiseMode();
        RefreshIdleWidgets();
        RefreshPluginChips();
        RebuildSystemStatusChips();
    }

    /// <summary>
    /// 专辑封面按显示尺寸解码，而不是把 3000×3000 的原始图完整读进内存。
    /// 256px 覆盖 2× Retina 的岛内与展开态显示，内存从数十 MB 降到几百 KB，
    /// 纯 Avalonia 托管 API，macOS 11 兼容通道同样可用。
    /// </summary>
    private static Bitmap? LoadBitmapSized(string path, int width)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.HighQuality);
        }
        catch
        {
            return null;
        }
    }

    private const int ArtworkDecodeWidth = 256;
    private const int PushImageDecodeWidth = 512;

    // 封面解码放到线程池：切歌时 UI 线程不再等待磁盘读取 + 缩放解码。
    private int _artworkLoadVersion;

    private void SetArtwork(string path)
    {
        if (path == _artworkPath) return;
        _artworkPath = path;
        var version = ++_artworkLoadVersion;
        if (path.Length == 0)
        {
            Set(ref _artwork, null, nameof(Artwork));
            return;
        }
        _ = Task.Run(() =>
        {
            var bmp = LoadBitmapSized(path, ArtworkDecodeWidth);
            if (version != Volatile.Read(ref _artworkLoadVersion)) return; // 已切到更新的曲目
            Raise(() =>
            {
                if (version != _artworkLoadVersion) return;
                Set(ref _artwork, bmp, nameof(Artwork));
            });
        });
    }

    private void TryRestorePlayback(MediaSnapshot snapshot)
    {
        if (_restoreApplied || _restoredTrackKey is null) return;
        _restoreApplied = true;
        if (!string.Equals(_restoredTrackKey, TrackKeyOf(snapshot.Track), StringComparison.OrdinalIgnoreCase)) return;
        if (_restoredPosition < 5) return;
        if (snapshot.DurationSeconds > 0 && _restoredPosition > snapshot.DurationSeconds - 5) return;
        // 仅当确实从曲目开头开始（<10s）才跳回上次位置，避免用户在时间轴中间手动重启时被打断
        if (snapshot.PositionSeconds > 10) return;
        _ = _coordinator.SeekAsync(_restoredPosition);
    }

    // ── 歌词 ─────────────────────────────────────────────────

    private async Task LoadLyricsAsync(MediaSnapshot snapshot)
    {
        try
        {
            var key = LyricsKeyOf(snapshot.Track);
            if (key == _lyricsKey) return;
            var result = await _lyricsService.GetLyricsAsync(snapshot);
            // 期间可能又切歌：只在仍为同一曲目时应用
            if (_currentTrackKey != TrackKeyOf(snapshot.Track)) return;
            _lyricsKey = key;
            _lyrics = result;
            _ttmlLineIndex.Clear();
            if (result.Ttml is not null)
            {
                foreach (var line in result.Ttml.Lines)
                {
                    if (!_ttmlLineIndex.ContainsKey(line.BeginSec)) _ttmlLineIndex[line.BeginSec] = line;
                }
            }
            _lyricIndex = -1;
            _lyricOffset = _settings.Current.LyricTimeOffsets.TryGetValue(key, out var off) ? Math.Clamp(off, -30, 30) : 0;
            UpdateLyricLine(_interpolatedPosition);
            OnPropertyChanged(nameof(LyricsSourceLabel));
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Mac lyrics load failed: {ex.Message}");
        }
    }

    private void ClearLyrics()
    {
        _lyrics = LyricsResult.Empty;
        _lyricsKey = "";
        _ttmlLineIndex.Clear();
        _lyricIndex = -1;
        Set(ref _lyricText, "", nameof(LyricText));
        Set(ref _nextLyricText, "", nameof(NextLyricText));
        Set(ref _lyricWords, null, nameof(LyricWords));
        OnPropertyChanged(nameof(HasLyrics));
    }

    /// <summary>歌词文件保存后调用：清空解析缓存，并让当前曲目立即重新读取本地歌词。</summary>
    public void ReloadLyrics()
    {
        _lyricsService.ClearCache();
        _lyricsKey = "";
        if (_snapshot is not null) _ = LoadLyricsAsync(_snapshot);
    }

    private void UpdateLyricLine(double position)
    {
        if (_lyrics.IsEmpty)
        {
            if (_lyricText.Length > 0) ClearLyrics();
            return;
        }
        var effPos = position - _lyricOffset;
        var idx = _lyrics.Document.IndexAt(TimeSpan.FromSeconds(Math.Max(0, effPos)));
        if (idx == _lyricIndex)
        {
            KaraokePosition = effPos;
            UpdateLineHighlight(effPos);
            return;
        }
        _lyricIndex = idx;
        var lines = _lyrics.Document.Lines;
        var lineText = idx >= 0 && idx < lines.Count ? lines[idx].Text : "";
        Set(ref _lyricText, lineText, nameof(LyricText));
        OnPropertyChanged(nameof(HasLyrics));

        // 本句时间窗（整行均分模式用；最后一行按 +6s 兜底）
        if (idx >= 0 && idx < lines.Count)
        {
            _lineStartSec = lines[idx].Time.TotalSeconds;
            _lineEndSec = idx + 1 < lines.Count ? lines[idx + 1].Time.TotalSeconds : _lineStartSec + 6;
        }
        else
        {
            _lineStartSec = _lineEndSec = 0;
        }

        // 该句若有 TTML 逐字时间轴 → 逐字卡拉OK；否则整行比例高亮
        IReadOnlyList<TtmlWord>? words = null;
        if (idx >= 0 && idx < lines.Count && _ttmlLineIndex.Count > 0)
        {
            words = FindTtmlWords(lines[idx].Time.TotalSeconds);
        }
        Set(ref _lyricWords, words, nameof(LyricWords));
        KaraokePosition = effPos;
        UpdateLineHighlight(effPos);
        UpdateNextLyric(idx);
    }

    private void UpdateLineHighlight(double effPos)
    {
        if (_lyricWords is not null || _lineEndSec <= _lineStartSec)
        {
            if (_lineHighlightFraction != 0) LineHighlightFraction = 0;
            return;
        }
        LineHighlightFraction = Math.Clamp((effPos - _lineStartSec) / (_lineEndSec - _lineStartSec), 0, 1);
    }

    private IReadOnlyList<TtmlWord>? FindTtmlWords(double lineStart)
    {
        // 容差 0.35s 匹配 TTML 行与 LRC 行（两个来源的时间轴可能有轻微偏差）
        foreach (var kv in _ttmlLineIndex)
        {
            if (Math.Abs(kv.Key - lineStart) < 0.35 && kv.Value.Words.Count > 0) return kv.Value.Words;
        }
        return null;
    }

    private void UpdateNextLyric(int idx)
    {
        var next = idx + 1 < _lyrics.Document.Lines.Count ? _lyrics.Document.Lines[idx + 1].Text : "";
        Set(ref _nextLyricText, next, nameof(NextLyricText));
    }

    // ── 推送 ─────────────────────────────────────────────────

    private void OnPushReceived(IslandPush push) => Raise(() =>
    {
        _pushes.RemoveAll(p => string.Equals(p.Id, push.Id, StringComparison.Ordinal));
        _pushes.Add(push);
        _notificationHistory.Record(push);

        // 心跳 / 进度回写会用同一个 Id 反复推送：只有首次出现，或标题/副标题实质变化时才弹系统通知，
        // 避免每个 tick 都刷一条横幅。正文变化（进度百分比等）只更新岛内卡片。
        var headline = string.Join('\n', push.Title, push.Subtitle);
        if (!_notifiedPushHeadlines.TryGetValue(push.Id, out var previous)
            || !string.Equals(previous, headline, StringComparison.Ordinal))
        {
            if (_notifiedPushHeadlines.Count >= 256) TrimNotifiedHeadlines();
            _notifiedPushHeadlines[push.Id] = headline;
            _notifications.Notify(push, _dndActive);
        }

        RefreshActivePush();
    });

    /// <summary>通知去重表容量兜底：保留仍在岛上的推送，清理其余历史 Id。</summary>
    private void TrimNotifiedHeadlines()
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in _pushes) live.Add(p.Id);
        var stale = new List<string>();
        foreach (var id in _notifiedPushHeadlines.Keys)
            if (!live.Contains(id)) stale.Add(id);
        foreach (var id in stale) _notifiedPushHeadlines.Remove(id);
    }

    private void OnPushRemoved(string id) => Raise(() =>
    {
        _pushes.RemoveAll(p => string.Equals(p.Id, id, StringComparison.Ordinal));
        _notifiedPushHeadlines.Remove(id);
        RefreshActivePush();
    });

    private void DismissPush(string id)
    {
        _api?.Remove(id);
        _pushes.RemoveAll(p => string.Equals(p.Id, id, StringComparison.Ordinal));
        RefreshActivePush();
    }

    private void RefreshActivePush()
    {
        var previous = _activePush;
        // 最高优先级 + 最近加入者优先
        IslandPush? best = null;
        for (var i = _pushes.Count - 1; i >= 0; i--)
        {
            var p = _pushes[i];
            if (best is null || p.PriorityRank > best.PriorityRank) best = p;
            if (p.PriorityRank == 2) break; // high 已是最优
        }
        _activePush = _dndActive ? null : best;
        if (!ReferenceEquals(previous, _activePush)) OnPropertyChanged(nameof(PushAccentBrush));

        PushButtons.Clear();
        if (_activePush?.Buttons is { Count: > 0 } buttons)
        {
            foreach (var b in buttons)
            {
                if (string.IsNullOrWhiteSpace(b.Label)) continue;
                PushButtons.Add(new IslandPushButtonView(b.Label, PushButtonCommand) { Source = b });
            }
        }

        if (_activePush is not null && !string.IsNullOrEmpty(_activePush.Image))
        {
            _ = LoadPushImageAsync(_activePush.Image);
        }
        else if (_pushImage is not null)
        {
            _pushImage = null;
        }

        PushInputValue = _activePush?.Input?.Value ?? "";
        OnPropertyChanged(nameof(HasPush));
        OnPropertyChanged(nameof(PushTitle));
        OnPropertyChanged(nameof(PushSubtitle));
        OnPropertyChanged(nameof(PushSubtitleVisible));
        OnPropertyChanged(nameof(PushBody));
        OnPropertyChanged(nameof(PushBodyVisible));
        OnPropertyChanged(nameof(PushIcon));
        OnPropertyChanged(nameof(PushProgressVisible));
        OnPropertyChanged(nameof(PushProgress));
        OnPropertyChanged(nameof(PushAccent));
        OnPropertyChanged(nameof(PushImageVisible));
        OnPropertyChanged(nameof(PushImage));
        OnPropertyChanged(nameof(PushButtonsVisible));
        OnPropertyChanged(nameof(PushInputVisible));
        OnPropertyChanged(nameof(PushInputPlaceholder));
        OnPropertyChanged(nameof(PushSubmitLabel));
        OnPropertyChanged(nameof(TypedAccentBrush));
        RaiseMode();
    }

    private async Task LoadPushImageAsync(string image)
    {
        try
        {
            Bitmap? bmp = null;
            if (image.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
            {
                var comma = image.IndexOf(',');
                if (comma > 0)
                {
                    var bytes = Convert.FromBase64String(image[(comma + 1)..]);
                    using var ms = new MemoryStream(bytes);
                    bmp = Bitmap.DecodeToWidth(ms, PushImageDecodeWidth, BitmapInterpolationMode.HighQuality);
                }
            }
            else if (image.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                var key = "push-" + ArtworkCache.CacheKey("push", "", image, "", "");
                var path = Path.Combine(AppPaths.ThumbCacheDir, key + ".img");
                if (!File.Exists(path))
                {
                    await ArtworkCache.DownloadAsync(image, key, CancellationToken.None);
                }
                if (File.Exists(path)) bmp = LoadBitmapSized(path, PushImageDecodeWidth);
            }
            else if (File.Exists(image))
            {
                bmp = LoadBitmapSized(image, PushImageDecodeWidth);
            }

            Raise(() =>
            {
                if (_activePush?.Image != image) return;
                _pushImage = bmp;
                OnPropertyChanged(nameof(PushImage));
            });
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Push image load failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 执行插件组件点击动作。插件与推送共用同一套 macOS 打开语义，
    /// 但不暴露 push / notify 回传（插件没有对应的推送 Id）。
    ///   url / launch → 系统打开
    ///   command      → /bin/sh -c（插件作者需自行确认命令安全）
    ///   settings / expand / collapse → 岛内动作
    /// </summary>
    private void HandlePluginChipAction(PluginChipView chip)
    {
        try
        {
            var value = chip.ClickValue ?? "";
            switch ((chip.ClickAction ?? "").Trim().ToLowerInvariant())
            {
                case "url":
                case "launch":
                    if (!string.IsNullOrWhiteSpace(value)) OpenWithSystem(value);
                    break;
                case "command":
                    if (!string.IsNullOrWhiteSpace(value)) _ = Task.Run(() => RunShell(value));
                    break;
                case "settings":
                    OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case "expand":
                    IsExpanded = true;
                    break;
                case "collapse":
                    IsExpanded = false;
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin chip action failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 执行推送动作：
    ///   url     → open（默认浏览器/系统打开）
    ///   launch  → open（应用包/文件路径）
    ///   command → /bin/sh -c（仅本机回环 API；请只信任可信推送方）
    ///   notify  → 通过 IslandApiServer 广播 push_button 事件回传推送方
    /// </summary>
    private void HandlePushAction(IslandPush push, string action, string value, string label)
    {
        try
        {
            switch ((action ?? "").Trim().ToLowerInvariant())
            {
                case "url":
                case "launch":
                    if (!string.IsNullOrWhiteSpace(value)) OpenWithSystem(value);
                    break;
                case "command":
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        _ = Task.Run(() => RunShell(value));
                    }
                    break;
                default: // notify（含 input 提交）
                    _api?.BroadcastPushButton(push.Id, label, value);
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Push action failed: {ex.Message}");
        }
    }

    private static void OpenWithSystem(string value)
    {
        var psi = new ProcessStartInfo { FileName = "/usr/bin/open", UseShellExecute = false };
        psi.ArgumentList.Add(value);
        Process.Start(psi);
    }

    private static void RunShell(string command)
    {
        try
        {
            var psi = new ProcessStartInfo { FileName = "/bin/sh", UseShellExecute = false };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(command);
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Push command failed: {ex.Message}");
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings s) => Raise(() =>
    {
        OnPropertyChanged(nameof(PushAccentBrush));
        OnPropertyChanged(nameof(TypedAccentBrush));
        UpdateDateText();
        ApplyPowerSettings();
        RefreshDnd();
        RefreshPluginChips();
        RebuildSystemStatusChips();
        _ = RefreshSystemStatusAsync();

        // 天气城市变化 → 立即重新拉取；清空 → 隐藏组件
        var city = (s.WeatherCity ?? "").Trim();
        if (!string.Equals(city, _lastWeatherCity, StringComparison.Ordinal))
        {
            _lastWeatherCity = city;
            if (city.Length == 0)
            {
                _weatherInfo = null;
                _weatherHours = Array.Empty<WeatherHourView>();
                RaiseWeatherProperties();
            }
            _ = RefreshWeatherAsync(force: true);
        }
        OnPropertyChanged(nameof(ShowWeather));
        OnPropertyChanged(nameof(ShowWeatherHourly));
        OnPropertyChanged(nameof(ShowWeatherAirQuality));
        OnPropertyChanged(nameof(ShowWeatherSunTimes));

        // 歌词来源相关设置变化 → 清缓存并重新加载当前曲目歌词
        if (_lastPreferredSource != s.LyricsPreferredSource || _lastAmll != s.AmllTtmlEnabled || _lastOnline != s.OnlineLyricsEnabled)
        {
            _lastPreferredSource = s.LyricsPreferredSource;
            _lastAmll = s.AmllTtmlEnabled;
            _lastOnline = s.OnlineLyricsEnabled;
            _lyricsService.ClearCache();
            _lyricsKey = "";
            if (_snapshot is not null) _ = LoadLyricsAsync(_snapshot);
        }
    });

    // ── 天气 / 勿扰 / 节能 ───────────────────────────────────

    private bool _onBattery;

    private void OnPowerSourceChanged(object? sender, bool onBattery) => Raise(() =>
    {
        if (_onBattery == onBattery) return;
        _onBattery = onBattery;
        ApplyPowerSettings();
    });

    /// <summary>低功耗：降低进度与时钟定时器频率（200ms → 500ms，1s → 3s）。</summary>
    private void ApplyPowerSettings()
    {
        var low = _settings.Current.LowPowerMode ||
                  (_settings.Current.AutoLowPowerOnBattery && _onBattery);
        _progressTimer.Interval = low ? 500 : 200;
        _widgetTimer.Interval = low ? 3000 : 1000;
    }

    /// <summary>按设置刷新勿扰状态；勿扰结束立即补显示暂缓的推送。</summary>
    private void RefreshDnd(bool force = false)
    {
        var active = DoNotDisturb.IsActive(_settings.Current);
        if (!force && active == _dndActive) return;
        _dndActive = active;
        OnPropertyChanged(nameof(DndActive));
        RefreshActivePush();
    }

    /// <summary>拉取天气；缓存由 WeatherService 负责，失败时静默保留旧值。</summary>
    private void RaiseWeatherProperties()
    {
        OnPropertyChanged(nameof(WeatherText));
        OnPropertyChanged(nameof(WeatherDetail));
        OnPropertyChanged(nameof(ShowWeather));
        OnPropertyChanged(nameof(WeatherHours));
        OnPropertyChanged(nameof(ShowWeatherHourly));
        OnPropertyChanged(nameof(ShowWeatherAirQuality));
        OnPropertyChanged(nameof(ShowWeatherSunTimes));
        OnPropertyChanged(nameof(WeatherAirText));
        OnPropertyChanged(nameof(WeatherSunText));
    }

    /// <summary>从当前小时开始截取 7 格，首格标为“现在”；数据缺失时回退到前 7 格。</summary>
    private static IReadOnlyList<WeatherHourView> BuildWeatherHours(IReadOnlyList<WeatherHour>? source)
    {
        if (source is null || source.Count == 0) return Array.Empty<WeatherHourView>();

        var start = 0;
        var nowHour = DateTime.Now.Hour;
        for (var i = 0; i < source.Count; i++)
        {
            if (!TryParseClockHour(source[i].Time, out var hour)) continue;
            if (hour >= nowHour) { start = i; break; }
        }

        var result = new List<WeatherHourView>(7);
        for (var i = start; i < source.Count && result.Count < 7; i++)
        {
            var h = source[i];
            result.Add(new WeatherHourView(
                result.Count == 0 ? "现在" : h.Time,
                WeatherGlyph.Emoji(h.Code),
                Math.Round(h.Temperature).ToString(CultureInfo.InvariantCulture) + "°",
                h.PrecipProbability >= 20 ? "💧" + h.PrecipProbability + "%" : ""));
        }
        return result;
    }

    private static bool TryParseClockHour(string? text, out int hour)
    {
        hour = 0;
        return !string.IsNullOrWhiteSpace(text)
               && text.Length >= 2
               && int.TryParse(text.Substring(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out hour)
               && hour is >= 0 and <= 23;
    }

    private static string FormatClock(string raw)
    {
        if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt.ToString("HH:mm", CultureInfo.InvariantCulture);
        return raw.Length >= 16 ? raw.Substring(11, 5) : raw;
    }

    private static string AirQualityLabel(int aqi) => aqi switch
    {
        <= 50 => "优",
        <= 100 => "良",
        <= 150 => "轻度污染",
        <= 200 => "中度污染",
        <= 300 => "重度污染",
        _ => "严重污染",
    };

    private async Task RefreshWeatherAsync(bool force)
    {
        var cities = WeatherCityList.Parse(_settings.Current.WeatherCity);
        if (cities.Count == 0) return;
        _weatherCities = cities;
        if (_weatherCityIndex >= cities.Count) _weatherCityIndex = 0;
        var city = cities[_weatherCityIndex];

        var interval = _settings.Current.LowPowerMode ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(10);
        if (!force && string.Equals(city, _weatherCity, StringComparison.OrdinalIgnoreCase)
            && DateTime.UtcNow - _weatherAttemptUtc < interval)
            return;
        if (Interlocked.Exchange(ref _weatherBusy, 1) == 1) return;

        _weatherCity = city;
        _weatherAttemptUtc = DateTime.UtcNow;
        try
        {
            var info = await _weather.GetWeatherAsync(city).ConfigureAwait(false);
            if (info is null) return;
            var hours = BuildWeatherHours(info.Hourly);
            Raise(() =>
            {
                _weatherInfo = info;
                _weatherHours = hours;
                RaiseWeatherProperties();
            });
        }
        finally
        {
            Interlocked.Exchange(ref _weatherBusy, 0);
        }
    }

    // ── 定时推进 ─────────────────────────────────────────────

    private void ProgressTick()
    {
        if (_snapshot is null) return;
        if (_isPlaying)
        {
            // 两次快照之间按墙钟连续推进（位置每 ~1s 由快照校正一次，帧率无关）
            var pos = _snapshot.PositionSeconds + _interpClock.Elapsed.TotalSeconds;
            if (_snapshot.DurationSeconds > 0) pos = Math.Min(pos, _snapshot.DurationSeconds);
            _interpolatedPosition = pos;
        }
        else
        {
            // 暂停：位置保持不动
            _interpolatedPosition = _snapshot.PositionSeconds;
        }
        UpdateProgressText();
        UpdateLyricLine(_interpolatedPosition);
    }

    private void UpdateProgressTimer()
    {
        if (_disposed != 0) return;
        if (_isPlaying) _progressTimer.Start();
        else _progressTimer.Stop();
    }

    private void UpdateProgressText()
    {
        var dur = _snapshot?.DurationSeconds ?? 0;
        var pos = Math.Max(0, _interpolatedPosition);
        _suppressSeek = true;
        ProgressValue = dur > 1 ? Math.Clamp(pos / dur, 0, 1) : 0;
        _suppressSeek = false;
        PositionText = FormatTime(pos);
        DurationText = FormatTime(Math.Max(0, dur));
    }

    private static string FormatTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private void WidgetTick()
    {
        _tick++;
        RefreshDnd();
        if (_tick % 60 == 0 && _weatherCities.Count > 1)
            _weatherCityIndex = (_weatherCityIndex + 1) % _weatherCities.Count;
        if (_tick % 15 == 0) _ = RefreshWeatherAsync(force: false);
        // 推送过期（服务端也会推 PushRemoved，这里兜底）与动态进度
        if (_pushes.Count > 0)
        {
            var now = DateTime.UtcNow;
            var removed = _pushes.RemoveAll(p => p.ExpiresAt is DateTime dt && dt <= now);
            if (removed > 0) RefreshActivePush();
            else if (_activePush?.ProgressDurationSeconds is int d && d > 0)
                OnPropertyChanged(nameof(PushProgress));
        }

        // 时钟（仅分钟变化时刷新绑定）
        var hhmm = DateTime.Now.ToString("HH:mm");
        if (hhmm != _clockText) Set(ref _clockText, hhmm, nameof(ClockText));
        if (_tick % 30 == 0) UpdateDateText();

        // 播放状态每 5 秒落盘（崩溃后尽量恢复）
        if (_tick % 5 == 0 && _snapshot is not null && _isPlaying) SavePlaybackState();

        _ = RefreshSystemStatusAsync();
        RefreshIdleWidgets();
    }

    // ── 插件组件 ─────────────────────────────────────────────

    /// <summary>替换某个插件贡献的组件；空列表会清空该插件的组件。</summary>
    public void SetPluginComponents(string pluginId, IReadOnlyList<PluginComponentSpec> components)
    {
        if (components is null) return;
        Raise(() =>
        {
            _pluginChips.RemoveAll(x => string.Equals(x.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
            foreach (var c in components)
                _pluginChips.Add(new PluginChip(pluginId, c.Id ?? "", c.Icon ?? "", c.Text ?? "", c.ToolTip ?? "",
                    c.ClickAction ?? "", c.ClickValue ?? "", c.ShowWhenPlaying, c.ShowWhenIdle, c.Order,
                    ParsePluginImage(c.Image), c.Progress, ParsePluginAccent(c.Color)));
            RefreshPluginChips();
        });
    }

    /// <summary>移除某个插件的全部组件。</summary>
    public void RemovePluginComponents(string pluginId)
    {
        Raise(() =>
        {
            _pluginChips.RemoveAll(x => string.Equals(x.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
            RefreshPluginChips();
        });
    }

    /// <summary>
    /// 把插件组件重建为展开态胶囊条。尊重组件设置页的 Idle/Playing 显隐开关；
    /// 最多显示 4 个，超出用 “+N” 汇总，保证展开窗口高度可预测。
    /// </summary>
    private void RefreshPluginChips()
    {
        var flags = _settings.Current.PluginComponents;
        var visible = _pluginChips
            .Where(x => PluginChipVisible(x.PluginId, flags) && (_hasMedia ? x.ShowWhenPlaying : x.ShowWhenIdle))
            .OrderBy(x => x.Order)
            .ThenBy(x => x.PluginId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _pluginChipsView.Clear();
        // 展开态两列换行：3 个真实组件 + 1 个 “+N” 汇总，最多两行，窗口高度可预测。
        const int maxChips = 3;
        foreach (var chip in visible.Take(maxChips))
            _pluginChipsView.Add(ToPluginChipView(chip));
        if (visible.Count > maxChips)
            _pluginChipsView.Add(new PluginChipView("", "more", "+" + (visible.Count - maxChips), "",
                "还有更多插件组件", "", "", PluginChipCommand));

        // 紧凑态与 Windows 对齐：插件随当前 Idle/Playing 状态出现，但只占一枚胶囊。
        _compactPluginChipsView.Clear();
        if (visible.Count > 0)
        {
            var chip = visible[0];
            var text = visible.Count > 1 ? $"{chip.Text} +{visible.Count - 1}" : chip.Text;
            var tooltip = visible.Count > 1
                ? chip.ToolTip + "\n还有 " + (visible.Count - 1) + " 个插件组件（展开查看）"
                : chip.ToolTip;
            _compactPluginChipsView.Add(new PluginChipView(chip.PluginId, chip.Id,
                string.IsNullOrWhiteSpace(chip.Icon) ? "◆" : chip.Icon, text, tooltip,
                chip.ClickAction, chip.ClickValue, PluginChipCommand));
        }

        OnPropertyChanged(nameof(ShowPluginChips));
        OnPropertyChanged(nameof(PluginChipRows));
        OnPropertyChanged(nameof(ShowCompactPluginChips));
        OnPropertyChanged(nameof(ShowDateInCompact));
        OnPropertyChanged(nameof(ShowCompactWeather));
    }

    private PluginChipView ToPluginChipView(PluginChip chip)
        => new(chip.PluginId, chip.Id, string.IsNullOrWhiteSpace(chip.Icon) ? "◆" : chip.Icon,
            chip.Text, chip.ToolTip, chip.ClickAction, chip.ClickValue, PluginChipCommand,
            chip.Image, chip.Progress, chip.AccentBrush);

    private static readonly Dictionary<string, Bitmap?> PluginImageCache = new(StringComparer.Ordinal);

    /// <summary>解析插件 data:image base64 图标；带小型缓存，避免每次刷新都重新解码。</summary>
    private static Bitmap? ParsePluginImage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
            return null;
        if (PluginImageCache.TryGetValue(value, out var cached)) return cached;
        Bitmap? bitmap = null;
        try
        {
            var idx = value.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var bytes = Convert.FromBase64String(value[(idx + 7)..].Trim());
                using var stream = new MemoryStream(bytes);
                bitmap = new Bitmap(stream);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("plugin image decode failed: " + ex.Message);
        }
        if (PluginImageCache.Count >= 32) PluginImageCache.Clear();
        PluginImageCache[value] = bitmap;
        return bitmap;
    }

    /// <summary>解析插件强调色（#RRGGBB / #AARRGGBB）；失败返回 null。</summary>
    private static IBrush? ParsePluginAccent(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try { return new SolidColorBrush(Color.Parse(value.Trim())); }
        catch { return null; }
    }

    /// <summary>插件组件是否在组件设置页被勾选显示（Idle/Playing 分别判断；缺省视为显示）。</summary>
    private bool PluginChipVisible(string pluginId, Dictionary<string, PluginComponentFlags> flags)
    {
        if (flags is not null)
        {
            if (flags.TryGetValue(pluginId, out var f))
                return _hasMedia ? f.Playing : f.Idle;
            foreach (var kv in flags)
                if (string.Equals(kv.Key, pluginId, StringComparison.OrdinalIgnoreCase))
                    return _hasMedia ? kv.Value.Playing : kv.Value.Idle;
        }
        return true;
    }

    private void RefreshIdleWidgets()
    {
        var shouldShow = _hasMedia || HasPush || _settings.Current.IslandAlwaysVisible || !_settings.Current.HideWhenNoMedia;
        if (IslandVisible != shouldShow) IslandVisible = shouldShow;
    }

    /// <summary>
    /// 每 5 秒保存一次播放位置。定时路径走线程池，避免磁盘 IO 卡 UI；
    /// 退出时 <paramref name="synchronous"/> = true，保证状态真正落盘后再结束进程。
    /// </summary>
    private void SavePlaybackState(bool synchronous = false)
    {
        try
        {
            if (_snapshot is null) return;
            var store = new PlaybackStateStore
            {
                TrackKey = TrackKeyOf(_snapshot.Track),
                PositionSeconds = _interpolatedPosition,
                Status = _isPlaying ? "Playing" : "Paused",
                SavedAtUtc = DateTime.UtcNow,
            };
            if (synchronous) store.Save();
            else _ = Task.Run(store.Save);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Save playback state failed: {ex.Message}");
        }
    }

    private void RaiseMode()
    {
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(ShowWeather));
    }

    private void UpdateDateText()
    {
        var now = DateTime.Now;
        var isZh = !(_settings.Current.Language ?? "zh-CN").StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var text = isZh
            ? $"{now:M月d日} {ZhWeekday(now.DayOfWeek)}"
            : now.ToString("ddd, MMM d", CultureInfo.GetCultureInfo("en-US"));
        Set(ref _dateText, text, nameof(DateText));
    }

    private static string ZhWeekday(DayOfWeek d) => d switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };

    internal static string TrackKeyOf(TrackInfo t) => $"{t.Artist}\u0001{t.Title}\u0001{t.Album}";

    /// <summary>与 Core LyricsService.TrackKey 相同的清洗规则（小写字母数字），保证歌词偏移等键跨平台一致。</summary>
    internal static string LyricsKeyOf(TrackInfo t) =>
        $"{SanitizeKey(t.Artist)}\u0001{SanitizeKey(t.Title)}\u0001{SanitizeKey(t.Album)}";

    private static string SanitizeKey(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>Segoe MDL2 私有区字形在 macOS 无字体，忽略；保留 emoji/普通字符。</summary>
    private static string NormalizeIcon(string icon)
    {
        if (string.IsNullOrEmpty(icon)) return "";
        var ch = icon[0];
        if (ch is >= '\uE000' and <= '\uF8FF') return "";
        return icon;
    }

    private static IBrush ResolveAccent(IslandPush? push, bool forText = false)
    {
        var fallback = push?.Type?.Trim().ToLowerInvariant() switch
        {
            "success" => Color.FromRgb(0x2E, 0xCC, 0x71),
            "warning" => Color.FromRgb(0xF1, 0xC4, 0x0F),
            "error" => Color.FromRgb(0xE7, 0x4C, 0x3C),
            _ => Color.FromRgb(0x6C, 0x5C, 0xE7),
        };
        var accent = (push?.Accent ?? "").Trim();
        if (accent.StartsWith("#") && TryParseColor(accent, out var c)) return new SolidColorBrush(c);
        return new SolidColorBrush(fallback);
    }

    private static bool TryParseColor(string hex, out Color color)
    {
        color = Colors.White;
        try
        {
            var s = hex.TrimStart('#');
            if (s.Length == 6) s = "FF" + s;
            if (s.Length != 8) return false;
            color = Color.FromArgb(
                Convert.ToByte(s[..2], 16), Convert.ToByte(s.Substring(2, 2), 16),
                Convert.ToByte(s.Substring(4, 2), 16), Convert.ToByte(s.Substring(6, 2), 16));
            return true;
        }
        catch { return false; }
    }

    private void Raise(Action action)
    {
        if (_sync is null || ReferenceEquals(_sync, SynchronizationContext.Current)) action();
        else _sync.Post(_ => action(), null);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _progressTimer.Stop();
        _progressTimer.Dispose();
        _widgetTimer.Stop();
        _widgetTimer.Dispose();
        _seekDebounce.Stop();
        _seekDebounce.Dispose();
        _weather.Dispose();
        _notificationHistory.Dispose();
        _coordinator.SnapshotChanged -= OnSnapshotChanged;
        _coordinator.MediaEnded -= OnMediaEnded;
        if (_api is not null)
        {
            _api.PushReceived -= OnPushReceived;
            _api.PushRemoved -= OnPushRemoved;
        }
        _settings.Changed -= OnSettingsChanged;
        _powerMonitor.Changed -= OnPowerSourceChanged;
        _powerMonitor.Dispose();
        SavePlaybackState(synchronous: true);
    }
}

/// <summary>推送按钮的绑定包装（命令 + 原按钮）。</summary>
public sealed record WeatherHourView(string Time, string Glyph, string Temperature, string Precipitation);

/// <summary>展开态插件组件胶囊条的一项（图标 / 图片 / 强调色 / 进度与 Windows 版对齐）。</summary>
public sealed record PluginChipView(string PluginId, string Id, string Icon, string Text, string ToolTip,
    string ClickAction, string ClickValue, RelayCommand Command,
    Bitmap? Image = null, double? Progress = null, IBrush? AccentBrush = null)
{
    public bool HasImage => Image is not null;
    public bool HasNoImage => Image is null;
    public bool HasProgress => Progress is not null;
    public bool HasAccent => AccentBrush is not null;
    public double ProgressValue => Progress ?? 0;
}

/// <summary>紧凑/展开态系统状态胶囊的一项。</summary>
public sealed record SystemStatusChipView(string Key, string Label, string Value,
    string CompactValue, string ToolTip);

public sealed class IslandPushButtonView
{
    public IslandPushButtonView(string label, RelayCommand command)
    {
        Label = label;
        Command = command;
    }

    public string Label { get; }
    public RelayCommand Command { get; }
    public IslandPushButton? Source { get; set; }
}
