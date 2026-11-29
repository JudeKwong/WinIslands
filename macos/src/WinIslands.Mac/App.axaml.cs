using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using WinIslands.Mac.Services;
using WinIslands.Mac.UI;
using WinIslands.Services;

namespace WinIslands.Mac;

public partial class App : Application
{
    private IslandViewModel? _vm;
    private MacMediaCoordinator? _coordinator;
    private IslandApiServer? _api;
    private IntegrationsService? _integrations;
    private PluginService? _plugins;
    private UpdaterService? _updater;
    private readonly HashSet<string> _pluginIds = new(StringComparer.OrdinalIgnoreCase);
    private TrayService? _tray;
    private MacGlobalHotkeys? _hotkeys;
    private SettingsService? _settings;
    private Views.SettingsWindow? _settingsWindow;
    private Views.LyricsEditorWindow? _lyricsEditorWindow;
    private Views.QuickLauncherWindow? _launcherWindow;
    private readonly List<Views.IslandWindow> _islandWindows = new();
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private (MonitorSelection Monitor, int Index) _monitorConfig;
    private int _foregroundState = -1;
    private UiHangWatchdog? _hangWatchdog;
    private Avalonia.Threading.DispatcherTimer? _uiHeartbeatTimer;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            AppPaths.EnsureDirectories();
            var settings = new SettingsService();
            _settings = settings;
            Views.SettingsWindow.ApplyThemeVariant(settings.Current.Theme);

            var cider = new CiderMediaProvider(settings);
            _coordinator = new MacMediaCoordinator(settings, cider, SynchronizationContext.Current);
            var lyrics = new LyricsService(settings, cider);

            // 上岛本地 API（默认开启，仅回环地址；Token 可选）
            // Island API: always construct the server so the user can toggle it at runtime,
            // then start/stop it from settings via SyncWithSettings().
            _integrations = new IntegrationsService();
            _integrations.ActionRequested += action =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() => HandleIslandApiAction(action));

            _api = new IslandApiServer(settings);
            _api.PushReceived += push =>
            {
                try { _integrations?.PublishPush(push); }
                catch (Exception ex) { AppLogger.Warn($"integrations push: {ex.Message}"); }
            };
            _api.PushRemoved += id =>
            {
                try { _integrations?.PublishRemoved(id); }
                catch (Exception ex) { AppLogger.Warn($"integrations removed: {ex.Message}"); }
            };
            _api.StatusProvider = BuildRuntimeStatus;
            _api.ActionRequested += action =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() => HandleIslandApiAction(action));
            _api.SyncWithSettings();

            // 插件系统：进程隔离运行，主程序只读取 stdout JSON 组件输出。
            _plugins = new PluginService();
            _plugins.ComponentsChanged += (_, e) =>
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    _pluginIds.Add(e.PluginId);
                    try { _vm?.SetPluginComponents(e.PluginId, e.Components); }
                    catch (Exception ex) { AppLogger.Warn($"plugin components: {ex.Message}"); }
                });
            };
            _plugins.PluginsReloaded += (_, _) =>
                Avalonia.Threading.Dispatcher.UIThread.Post(SyncPluginComponentsFromService);

            _vm = new IslandViewModel(_coordinator, settings, lyrics, _api, SynchronizationContext.Current,
                new WeatherService());
            var islandVm = _vm;
            // 岛隐藏时暂停插件周期运行，恢复显示后按原间隔继续；避免后台空转。
            islandVm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IslandViewModel.IslandVisible))
                    _plugins?.SetSuspended(!islandVm.IslandVisible);
            };
            _integrations.Apply(settings.Current, _api);
            _monitorConfig = (settings.Current.Monitor, settings.Current.MonitorIndex);
            RebuildIslandWindows();
            _settingsWindow = new Views.SettingsWindow(settings, _api, _integrations, _vm.NotificationHistory, _plugins);
            _settingsWindow.OpenLyricsEditorRequested += (_, _) => ShowLyricsEditor();

            _vm.OpenSettingsRequested += (_, _) => ShowSettings();
            _vm.QuitRequested += (_, _) => Quit(desktop);

            _hotkeys = new MacGlobalHotkeys(
                toggleVisible: () =>
                {
                    if (_tray is not null) _tray.ToggleIsland();
                    else ToggleIslandWindows();
                },
                playPause: () => _vm?.PlayPauseCommand.Execute(null),
                next: () => _vm?.NextCommand.Execute(null),
                previous: () => _vm?.PreviousCommand.Execute(null),
                expand: () => _vm?.ToggleExpandCommand.Execute(null),
                launcher: ShowQuickLauncher);
            _hotkeys.Apply(settings.Current);

            settings.Changed += OnSettingsChanged;

            _tray = new TrayService(this, _vm,
                () => _islandWindows.Cast<Window>().ToList(), ShowSettings,
                ShowLyricsEditor, () => ShowSettings(4), ShowQuickLauncher, () => Quit(desktop));

            // 菜单栏常驻：仅通过托盘「退出」结束进程（窗口关闭一律改写为隐藏）
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += (_, _) => DisposeServices();
            if (_islandWindows.Count > 0) desktop.MainWindow = _islandWindows[0];

            _coordinator.Start();
            StartUiHangWatchdog();

            // 自动更新：仅在用户开启时联网；发现新版本以岛内卡片提示，点击打开发布页。
            _updater = new UpdaterService();
            _updater.NewVersionAvailable += (version, url) =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() => ShowUpdateAvailable(version, url));
            if (settings.Current.AutoUpdateCheck) _ = _updater.CheckAsync();

            // 插件扫描推迟到首帧之后，避免与窗口创建抢主线程。
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    _plugins?.SetSuspended(!islandVm.IslandVisible);
                    _plugins?.Start();
                }
                catch (Exception ex) { AppLogger.Warn($"plugin start: {ex.Message}"); }
            }, Avalonia.Threading.DispatcherPriority.Background);

            StartupBenchmark.Schedule(desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>多屏模式：为每块屏幕各复制一个岛窗口；其余模式使用单个窗口并跟随所选屏幕。</summary>
    private void RebuildIslandWindows()
    {
        if (_vm is null || _settings is null) return;
        var wasVisible = _islandWindows.Count == 0 || _islandWindows.Any(w => w.IsVisible);
        foreach (var window in _islandWindows) window.CloseForQuit();
        _islandWindows.Clear();

        var first = new Views.IslandWindow(_vm, _settings);
        AttachIslandWindow(first);
        _islandWindows.Add(first);

        if (_settings.Current.Monitor == MonitorSelection.All)
        {
            var screens = first.Screens.All;
            for (var i = 1; i < screens.Count; i++)
            {
                var extra = new Views.IslandWindow(_vm, _settings, screens[i]);
                AttachIslandWindow(extra);
                _islandWindows.Add(extra);
            }
        }

        if (_desktop is not null) _desktop.MainWindow = first;
        if (wasVisible)
        {
            foreach (var window in _islandWindows)
            {
                if (!window.IsVisible) window.Show();
            }
        }
        UpdateForegroundState();
    }

    /// <summary>
    /// 订阅岛窗口的可见性/最小化变化：全部隐藏或最小化时把媒体轮询降频到 5s/10s，
    /// 重新出现时立即刷新一次并恢复 1s/2.5s。多屏重建后窗口是新对象，需重新挂接。
    /// </summary>
    private void AttachIslandWindow(Views.IslandWindow window)
    {
        window.Opened += (_, _) => UpdateForegroundState();
        window.Closed += (_, _) => UpdateForegroundState();
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty)
                UpdateForegroundState();
        };
    }

    /// <summary>任一岛窗口可见且未最小化即视为前台；状态未变时不做任何操作。</summary>
    private void UpdateForegroundState()
    {
        if (_coordinator is null) return;
        var foreground = false;
        foreach (var window in _islandWindows)
        {
            if (!window.IsVisible || window.WindowState == WindowState.Minimized) continue;
            foreground = true;
            break;
        }
        var next = foreground ? 1 : 0;
        if (Interlocked.Exchange(ref _foregroundState, next) == next) return;
        _coordinator.SetForeground(foreground);
    }

    private void OnSettingsChanged(object? sender, AppSettings s)
    {
        // 设置可能由后台线程触发（例如 API / MQTT 命令）；窗口重建与热键重注册必须回到 UI 线程。
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => OnSettingsChanged(sender, s));
            return;
        }

        if (s.Monitor != _monitorConfig.Monitor || s.MonitorIndex != _monitorConfig.Index)
        {
            _monitorConfig = (s.Monitor, s.MonitorIndex);
            RebuildIslandWindows();
        }
        _hotkeys?.Apply(s);

        // Island API: enabled/port/LAN changes restart in place; webhook/MQTT reconnect on config change.
        _api?.SyncWithSettings();
        if (_api is not null) _integrations?.Apply(s, _api);
    }

    /// <summary>UI 线程每秒心跳；后台看门狗只在连续 30 秒无心跳时触发恢复。</summary>
    private void StartUiHangWatchdog()
    {
        _hangWatchdog = new UiHangWatchdog(TimeSpan.FromSeconds(30));
        _hangWatchdog.HardHangDetected += OnHardHangDetected;
        _hangWatchdog.Start();

        _uiHeartbeatTimer = new Avalonia.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _uiHeartbeatTimer.Tick += (_, _) => _hangWatchdog?.Beat();
        _uiHeartbeatTimer.Start();
        AppLogger.Info("UI hang watchdog started: hard threshold 30s, heartbeat 1s.");
    }

    private void OnHardHangDetected(TimeSpan age)
    {
        AppLogger.Warn($"UI hard hang detected for {age.TotalSeconds:0.0}s (threshold 30s).");
        if (_settings?.Current.AutoRestartOnHang != true)
        {
            AppLogger.Warn("Auto restart on hang is disabled; leaving process running for diagnostics.");
            return;
        }

        if (!TryScheduleAppRestart())
        {
            AppLogger.Warn("Could not locate the .app bundle; automatic recovery restart was not scheduled.");
            return;
        }

        AppLogger.Warn("Recovery restart scheduled; exiting unresponsive process.");
        Environment.Exit(0);
    }

    /// <summary>旧进程退出后延迟 1 秒再启动新实例，避免两个进程同时争抢单实例锁。</summary>
    private static bool TryScheduleAppRestart()
    {
        var bundle = FindAppBundle();
        if (bundle is null) return false;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "/bin/sh",
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add("sleep 1; /usr/bin/open -n \"$1\"");
            startInfo.ArgumentList.Add("winislands-restart");
            startInfo.ArgumentList.Add(bundle);
            return Process.Start(startInfo) is not null;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Recovery restart helper failed: {ex.Message}");
            return false;
        }
    }

    private static string? FindAppBundle()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        for (var i = 0; i < 5 && dir is not null; i++, dir = dir.Parent)
        {
            if (string.Equals(dir.Extension, ".app", StringComparison.OrdinalIgnoreCase))
                return dir.FullName;
        }
        return null;
    }

    /// <summary>Snapshot handed to /v1/status, MQTT and Home Assistant discovery.</summary>
    private IslandRuntimeStatus BuildRuntimeStatus()
    {
        var vm = _vm;
        return new IslandRuntimeStatus
        {
            Visible = vm?.IslandVisible ?? false,
            Page = vm?.Mode.ToString().ToLowerInvariant() ?? "idle",
            HasMedia = vm?.HasMedia ?? false,
            Title = vm?.TrackTitle ?? "",
            Artist = vm?.TrackArtist ?? "",
            Playing = vm?.IsPlaying ?? false,
            DoNotDisturb = _settings is not null && DoNotDisturb.IsActive(_settings.Current),
            ActivePushes = _api?.ActivePushes.Count ?? 0,
            UpdatedAt = DateTime.Now,
        };
    }

    /// <summary>Shared command whitelist for the HTTP API and MQTT automation channels.</summary>
    private void HandleIslandApiAction(string action)
    {
        switch ((action ?? "").Trim().ToLowerInvariant())
        {
            case "toggle-dnd":
                if (_settings is null) return;
                var on = !DoNotDisturb.IsActive(_settings.Current);
                _settings.Update(s => s.DoNotDisturbManual = on);
                break;
            case "toggle-visible":
                ToggleIslandWindows();
                break;
            case "open-settings":
                ShowSettings();
                break;
            case "open-lyrics":
                ShowLyricsEditor();
                break;
            case "test-notification":
                _api?.AddOrUpdate(new IslandPush
                {
                    Id = "api:test",
                    Title = "WinIslands",
                    Subtitle = "Island API connected",
                    Body = "Automation channels are working.",
                    Icon = "\u2713",
                    Type = "success",
                    DurationSeconds = 5,
                });
                break;
            case "next-page":
            case "prev-page":
                // The macOS island has no paging model yet; acknowledge without faking state.
                AppLogger.Info($"Island API action '{action}' has no macOS mapping");
                break;
            default:
                AppLogger.Warn($"Island API ignored unknown action: {action}");
                break;
        }
    }

    /// <summary>插件重新扫描后，清理已失效插件贡献的岛组件（被禁用/删除的插件不再显示）。</summary>
    private void SyncPluginComponentsFromService()
    {
        if (_vm is null || _plugins is null) return;
        var live = new HashSet<string>(_plugins.Plugins.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var id in _pluginIds.ToArray())
        {
            if (live.Contains(id)) continue;
            _pluginIds.Remove(id);
            try { _vm.RemovePluginComponents(id); }
            catch (Exception ex) { AppLogger.Warn($"plugin cleanup: {ex.Message}"); }
        }
    }

    /// <summary>发现新版本时的岛内提示；点击打开 GitHub Releases。</summary>
    private void ShowUpdateAvailable(string version, string url)
    {
        try
        {
            _api?.AddOrUpdate(new IslandPush
            {
                Id = "update:available",
                Title = "发现新版本 " + version,
                Subtitle = "WinIslands",
                Body = "点击打开 GitHub Releases 获取更新。",
                Icon = "⬆",
                Type = "info",
                DurationSeconds = 12,
                Click = new IslandPushButton { Action = "url", Value = url },
            });
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"update push failed: {ex.Message}");
        }
    }

    private void ToggleIslandWindows()
    {
        if (_islandWindows.Count == 0) return;
        if (_islandWindows.Any(w => w.IsVisible))
        {
            foreach (var window in _islandWindows) window.Hide();
        }
        else
        {
            foreach (var window in _islandWindows) window.Show();
        }
        UpdateForegroundState();
    }

    /// <summary>逐字歌词编辑器单例：首次打开创建，关闭后再次点击重新创建。</summary>
    private void ShowLyricsEditor()
    {
        if (_settings is null || _coordinator is null || _vm is null) return;
        if (_lyricsEditorWindow is null)
        {
            _lyricsEditorWindow = new Views.LyricsEditorWindow(_settings, _coordinator, _vm.ReloadLyrics);
            _lyricsEditorWindow.Closed += (_, _) => _lyricsEditorWindow = null;
        }
        _lyricsEditorWindow.Show();
        _lyricsEditorWindow.Activate();
    }

    private void ShowQuickLauncher()
    {
        if (_settings is null) return;
        if (_launcherWindow is null)
            _launcherWindow = new Views.QuickLauncherWindow(_settings);
        _launcherWindow.ShowOrToggle();
    }

    private void ShowSettings() => ShowSettings(0);
    private void ShowSettings(int pageIndex)
    {
        if (_settingsWindow is null) return;
        _settingsWindow.SelectPage(pageIndex);
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void Quit(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _settingsWindow?.CloseForQuit();
        _lyricsEditorWindow?.Close();
        _launcherWindow?.Close();
        foreach (var window in _islandWindows) window.CloseForQuit();
        desktop.Shutdown();
    }

    private void DisposeServices()
    {
        if (_settings is not null) _settings.Changed -= OnSettingsChanged;
        _settings = null;
        _uiHeartbeatTimer?.Stop();
        _uiHeartbeatTimer = null;
        _hangWatchdog?.Dispose();
        _hangWatchdog = null;
        _vm?.Dispose();
        _vm = null;
        _coordinator?.Dispose();
        _coordinator = null;
        _plugins?.Dispose();
        _plugins = null;
        _updater = null;
        _integrations?.Dispose();
        _integrations = null;
        _api?.Dispose();
        _api = null;
        _hotkeys?.Dispose();
        _hotkeys = null;
        _tray?.Dispose();
        _tray = null;
    }
}
