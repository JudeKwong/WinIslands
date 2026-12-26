using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Point = System.Windows.Point;
using DragEventArgs = System.Windows.DragEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Media;
using Microsoft.Win32;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using MessageBox = System.Windows.MessageBox;
using WinIslands.Diagnostics;
using WinIslands.Services;
using ThemeMode = WinIslands.Services.ThemeMode;
using Color = System.Windows.Media.Color;
using Brush = System.Windows.Media.Brush;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace WinIslands.UI;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm;
    private readonly SettingsService _service;
    private readonly CiderMediaProvider? _cider;
    private readonly DispatcherTimer _autoApply;
    private readonly DispatcherTimer _saveDebounce;
    private readonly UpdaterService? _updater;
    private readonly IslandViewModel? _island;
    private readonly PluginService? _plugins;
    private readonly IntegrationsService? _integrations;
    private readonly Action? _openPluginManager;
    private readonly Action? _openPluginMarket;
    private readonly Action? _openPluginFolder;
    private readonly Action? _openPluginGuide;
    private string _lastAppliedJson;
    private bool _sizeSlidersInitialized; // 初始化期间不触发"手动调整关闭自动"
    private bool _audioOutputLoading;     // 音频输出下拉初始化期间不触发切换

    /// <summary>具名语言切换处理器：Closed 时退订，避免静态事件反复持有已关闭的设置窗口。</summary>
    private readonly EventHandler _onLanguageChanged;
    private readonly EventHandler<AppSettings> _onSettingsChanged;
    private EventHandler? _pluginsReloaded;
    private SelectionChangedEventHandler? _onTabChanged;

    public SettingsWindow(SettingsViewModel vm, SettingsService service, CiderMediaProvider? cider,
        UpdaterService? updater,
        IslandViewModel? island,
        PluginService? plugins,
        Action? openPluginManager,
        Action? openPluginFolder,
        Action? openPluginGuide,
        Action? openPluginMarket = null,
        IntegrationsService? integrations = null)
    {
        _vm = vm;
        _service = service;
        _cider = cider;
        _updater = updater;
        _island = island;
        _plugins = plugins;
        _integrations = integrations;
        _openPluginManager = openPluginManager;
        _openPluginMarket = openPluginMarket;
        _openPluginFolder = openPluginFolder;
        _openPluginGuide = openPluginGuide;
        DataContext = vm;
        InitializeComponent();
        // 设置窗口使用不透明纯色底板：不启用 DWM 亚克力/模糊，也没有玻璃叠层。
        ToolWindowBackdrop.ApplySolid(this, Root, ThemeHelper.IsSystemDark());
        _onSettingsChanged = (_, settings) =>
        {
            try
            {
                var dark = settings.Theme switch
                {
                    WinIslands.Services.ThemeMode.Light => false,
                    WinIslands.Services.ThemeMode.Dark => true,
                    _ => ThemeHelper.IsSystemDark(),
                };
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero) WindowEffects.ApplyDarkMode(hwnd, dark);
                ApplyPalette(dark);
            }
            catch { /* 主题刷新失败不影响设置操作 */ }
        };
        _service.Changed += _onSettingsChanged;

        // 初始化完成后显式设置初始选中页（不在 XAML 里用 IsSelected，避免解析期提前触发事件）
        SelectNavForTab(0);
        MainTabs.SelectedIndex = 0;

        ApplyLocalization();
        TxtMailPass.Password = _vm.Working.MailPassword; // PasswordBox 不支持绑定，回填初值
        InitAudioOutput();
        InitCardStyle();
        InitUpdateChannel();
        InitIslandIntegrations();
        InitIntegrationHealth();

        // 插件：设置页内展示已加载插件，并连接插件管理器/插件目录/开发指南。
        BtnInstallPluginFile.IsEnabled = _plugins is not null;
        BtnOpenPluginFolder.IsEnabled = _openPluginFolder is not null;
        BtnOpenPluginGuide.IsEnabled = _openPluginGuide is not null;
        BtnReloadPlugins.IsEnabled = _plugins is not null;
        if (_plugins is not null)
        {
            _pluginsReloaded = (_, _) => RefreshPluginList();
            _plugins.PluginsReloaded += _pluginsReloaded;
        }

        UpdatePluginDependencyHint();

        // 即时生效：轮询检测 Working 变化并立即应用（无保存按钮）
        _lastAppliedJson = SettingsService.Serialize(_vm.Working);
        _autoApply = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _saveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _saveDebounce.Tick += async (_, _) => { _saveDebounce.Stop(); await _service.SaveAsync().ConfigureAwait(true); };
        _autoApply.Tick += (_, _) => AutoApply();
        _autoApply.Start();

        // 语言切换后立即刷新界面文案（具名处理器，关闭时退订，避免静态事件持有窗口导致泄漏）
        _onLanguageChanged = (_, _) => ApplyLocalization();
        Localization.LanguageChanged += _onLanguageChanged;

        // 关闭时兜底保存最后一次改动，并释放定时器/事件订阅（设置窗每次打开都会新建）
        Closed += (_, _) =>
        {
            try { _vm.Save(); } catch { }
            try { DisposeMarket(); } catch { }
            try { if (_plugins is not null && _pluginsReloaded is not null) _plugins.PluginsReloaded -= _pluginsReloaded; } catch { }
            try { _vm.Dispose(); } catch { }
            try { _autoApply.Stop(); } catch { }
            try { _saveDebounce.Stop(); } catch { }
            try { Localization.LanguageChanged -= _onLanguageChanged; } catch { }
            try { _service.Changed -= _onSettingsChanged; } catch { }
            try { if (MainTabs != null && _onTabChanged is not null) MainTabs.SelectionChanged -= _onTabChanged; } catch { }
        };

        // 初始化完成后才允许"手动调整关闭自动"
        Loaded += (_, _) =>
        {
            _sizeSlidersInitialized = true;
            FixInheritedBlackText();
            // Tab 切换后可能延迟创建可视元素，重新执行黑字兜底修复
            if (MainTabs != null)
            {
                _onTabChanged ??= (_, _) =>
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(FixInheritedBlackText));
                MainTabs.SelectionChanged -= _onTabChanged;
                MainTabs.SelectionChanged += _onTabChanged;
            }
        };

        // 液态玻璃：整窗最底层的图层，跟随外观模式；关闭时就是原来的实色底板。
        InitializeLiquidGlass();
    }
        /// <summary>兜底修复：深色模式下模板/继承链断裂处 TextBlock 会回退为默认黑色。
        /// 遍历可视树，将“未显式设置前景色且当前继承结果为纯黑”的文本统一改为主题主文字色（动态资源，跟随深浅主题）。</summary>
        private void FixInheritedBlackText()
        {
            try
            {
                WalkTextBlocks(this);
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"FixInheritedBlackText failed: {ex.Message}");
            }
        }

        private void WalkTextBlocks(DependencyObject root)
        {
            var pending = new Stack<DependencyObject>();
            var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
            pending.Push(root);

            while (pending.Count > 0)
            {
                var parent = pending.Pop();
                if (!visited.Add(parent)) continue;

                if (parent is System.Windows.Controls.TextBlock tb
                    && tb.ReadLocalValue(System.Windows.Controls.TextBlock.ForegroundProperty) == DependencyProperty.UnsetValue)
                {
                    var eff = tb.Foreground as SolidColorBrush;
                    if (eff != null && eff.Color == Colors.Black)
                        tb.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextPrimaryBrush");
                }

                int count;
                try { count = VisualTreeHelper.GetChildrenCount(parent); }
                catch (InvalidOperationException) { continue; }

                for (int i = 0; i < count; i++)
                {
                    try { pending.Push(VisualTreeHelper.GetChild(parent, i)); }
                    catch (InvalidOperationException) { }
                }
            }
        }

    /// <summary>填充音频输出设备下拉框（默认选中系统当前默认设备）。</summary>
    private void InitAudioOutput()
    {
        try
        {
            if (CboAudioOutput is null) return;
            var devices = SystemVolume.GetDevices();
            CboAudioOutput.ItemsSource = devices;
            _audioOutputLoading = true;
            CboAudioOutput.SelectedItem = devices.FirstOrDefault(d => d.IsDefault) ?? devices.FirstOrDefault();
            _audioOutputLoading = false;
        }
        catch (Exception ex)
        {
            _audioOutputLoading = false;
            AppLogger.Warn($"初始化音频输出列表失败: {ex.Message}");
        }
    }

    /// <summary>切换系统默认输出设备（IPolicyConfig 为未公开接口，已打开的播放器需重启后生效）。</summary>
    private void AudioOutput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_audioOutputLoading || CboAudioOutput.SelectedItem is not SystemVolume.AudioDeviceInfo dev) return;
        try
        {
            if (SystemVolume.SetDefaultDevice(dev.Id) && TxtAudioOutputNote is not null)
                TxtAudioOutputNote.Text = Localization.Get("Media_AudioOutputApplied");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"切换音频输出失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 「恢复默认参数」：把自定义参数恢复成当前所选质感的预设值。
    /// AppSettings 是 POCO（不实现 INotifyPropertyChanged），所以改完要让视图模型重新广播 Working，
    /// 否则滑块不会刷新。
    /// </summary>
    private void GlassParamsReset_Click(object sender, RoutedEventArgs e)
    {
        var defaults = WinIslands.Glass.GlassMaterial.ForPreset(_vm.Working.LiquidGlassMode);
        var w = _vm.Working;
        w.LiquidGlassTransparency = defaults.Transparency;
        w.LiquidGlassBlur = defaults.Blur;
        w.LiquidGlassRefraction = defaults.Refraction;
        w.LiquidGlassEdge = defaults.Edge;
        w.LiquidGlassDispersion = defaults.Dispersion;
        w.LiquidGlassHighlight = defaults.Highlight;
        w.LiquidGlassTint = "#" + defaults.Tint.ToString("X6");
        _vm.RefreshWorking();
    }

    /// <summary>滚轮滚动当前页签的 ScrollViewer（避免被 ComboBox/Slider 拦截）。</summary>
    private void Root_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject d) return;
        var sv = FindAncestor<System.Windows.Controls.ScrollViewer>(d);
        if (sv is null) return;

        // 纵向优先；横向 ScrollViewer（如组件顺序条）转横向滚动
        if (sv.ComputedVerticalScrollBarVisibility == System.Windows.Visibility.Visible)
        {
            sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta);
            e.Handled = true;
        }
        else if (sv.ComputedHorizontalScrollBarVisibility == System.Windows.Visibility.Visible)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    /// <summary>组件顺序条：滚轮转横向滚动（内容未超宽时无效果，不影响外层纵向滚动）。</summary>
    private void OrderScroll_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is System.Windows.Controls.ScrollViewer sv
            && sv.ComputedHorizontalScrollBarVisibility == System.Windows.Visibility.Visible)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : class
    {
        while (d is not null)
        {
            if (d is T t) return t;
            d = System.Windows.Media.VisualTreeHelper.GetParent(d)
                ?? System.Windows.LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
    private void AutoApply()
    {
        try
        {
            var j = SettingsService.Serialize(_vm.Working);
            if (j != _lastAppliedJson)
            {
                _lastAppliedJson = j;
                _vm.Save(persist: false);
                _saveDebounce.Stop();
                _saveDebounce.Start();
            }


        }
        catch { /* ignore */ }
    }

    // ───────────── 上岛 API：局域网 / 配对 / 设备 ─────────────

    private sealed class IslandDeviceRow
    {
        public string Display { get; init; } = "";
        public IslandPairedDevice? Device { get; init; }
    }

    private DispatcherTimer? _islandTimer;
    private string _islandDeviceSignature = "";

    private void InitIslandIntegrations()
    {
        UpdateIslandLanState();
        UpdateIslandPairStatus();
        RefreshIslandDevices();
        _islandTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _islandTimer.Tick += (_, _) => { UpdateIslandPairStatus(); RefreshIslandDevices(); };
        _islandTimer.Start();
        Closed += (_, _) => _islandTimer?.Stop();
    }

    private DispatcherTimer? _integrationTimer;
    private bool _integrationTestRunning;

    /// <summary>#30：实时展示 MQTT 连接状态，并提供 Webhook / MQTT 端到端测试。</summary>
    private void InitIntegrationHealth()
    {
        UpdateIntegrationHealth();
        _integrationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _integrationTimer.Tick += (_, _) => UpdateIntegrationHealth();
        _integrationTimer.Start();
        Closed += (_, _) => _integrationTimer?.Stop();
    }

    private void UpdateIntegrationHealth()
    {
        if (TxtMqttState is null) return;
        if (_integrations is null)
        {
            TxtMqttState.Text = Localization.Get("Mqtt_NotConfigured");
            BtnTestWebhook.IsEnabled = false;
            BtnTestMqtt.IsEnabled = false;
            return;
        }

        BtnTestWebhook.IsEnabled = !_integrationTestRunning;
        BtnTestMqtt.IsEnabled = !_integrationTestRunning;
        if (!_integrations.MqttConfigured)
        {
            TxtMqttState.Text = Localization.Get("Mqtt_NotConfigured");
            return;
        }
        if (_integrations.MqttConnected)
        {
            TxtMqttState.Text = Localization.Get("Mqtt_Connected");
            return;
        }
        var error = _integrations.MqttLastError;
        TxtMqttState.Text = Localization.Get("Mqtt_Retrying")
            + (string.IsNullOrWhiteSpace(error) ? "" : " · " + CompactStatus(error));
    }

    private static string CompactStatus(string text)
        => text.Length <= 120 ? text : text[..117] + "…";

    private async void TestWebhook_Click(object sender, RoutedEventArgs e)
    {
        if (_integrations is null)
        {
            TxtIntegrationTestStatus.Text = Localization.Get("Integration_TestFailed");
            return;
        }
        _integrationTestRunning = true;
        BtnTestWebhook.IsEnabled = BtnTestMqtt.IsEnabled = false;
        TxtIntegrationTestStatus.Text = Localization.Get("Integration_Testing");
        try
        {
            var result = await _integrations.TestWebhookAsync(_vm.Working);
            TxtIntegrationTestStatus.Text = string.Format(
                Localization.Get(result.Success ? "Webhook_TestOk" : "Webhook_TestFail"),
                CompactStatus(result.Message));
        }
        finally
        {
            _integrationTestRunning = false;
            UpdateIntegrationHealth();
        }
    }

    private async void TestMqtt_Click(object sender, RoutedEventArgs e)
    {
        if (_integrations is null)
        {
            TxtIntegrationTestStatus.Text = Localization.Get("Integration_TestFailed");
            return;
        }
        _integrationTestRunning = true;
        BtnTestWebhook.IsEnabled = BtnTestMqtt.IsEnabled = false;
        TxtIntegrationTestStatus.Text = Localization.Get("Integration_Testing");
        try
        {
            var result = await _integrations.TestMqttAsync(_vm.Working);
            TxtIntegrationTestStatus.Text = string.Format(
                Localization.Get(result.Success ? "Mqtt_TestOk" : "Mqtt_TestFail"),
                CompactStatus(result.Message));
        }
        finally
        {
            _integrationTestRunning = false;
            UpdateIntegrationHealth();
        }
    }

    private static string? FindLanAddress()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                    return ip;
                }
            }
        }
        catch { /* no network */ }
        return null;
    }

    private void UpdateIslandLanState()
    {
        var port = Math.Clamp(_vm.Working.IslandApiPort, 1, 65535);
        var ip = FindLanAddress();
        TxtIslandLanAddress.Text = ip is null ? "—" : $"http://{ip}:{port}/";
        var lan = _vm.Working.IslandApiAllowLan;
        BtnIslandCopyLan.IsEnabled = ip is not null;
        BtnIslandPairCode.IsEnabled = lan;
        BtnIslandRemoveDevice.IsEnabled = lan;
        BtnIslandGenToken.IsEnabled = lan;
        BtnIslandCopyToken.IsEnabled = lan;
        TxtIslandLanFallback.Visibility = lan && ip is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void IslandLan_Changed(object sender, RoutedEventArgs e) => UpdateIslandLanState();

    private void UpdateIslandPairStatus()
    {
        var s = _service.Current;
        var left = s.IslandApiPairingExpiresAt - DateTime.Now;
        if (!string.IsNullOrWhiteSpace(s.IslandApiPairingCode) && left > TimeSpan.Zero)
        {
            TxtIslandPairCode.Text = s.IslandApiPairingCode;
            TxtIslandPairStatus.Text = string.Format(Localization.Get("Island_PairCountdown"), (int)Math.Ceiling(left.TotalSeconds));
        }
        else
        {
            TxtIslandPairCode.Text = "· · · · · ·";
            TxtIslandPairStatus.Text = "";
        }
    }

    private void RefreshIslandDevices()
    {
        var devices = _service.Current.IslandApiPairedDevices;
        var signature = string.Join("|", devices.Select(d => d.Id + ":" + d.LastSeenAt.Ticks));
        if (signature == _islandDeviceSignature) return;
        _islandDeviceSignature = signature;
        var selected = (LstIslandDevices.SelectedItem as IslandDeviceRow)?.Device?.Id;
        LstIslandDevices.ItemsSource = devices
            .Select(d => new IslandDeviceRow
            {
                Display = $"{d.Name} · {d.LastAddress} · {d.LastSeenAt:MM-dd HH:mm}",
                Device = d,
            })
            .ToList();
        if (selected is not null)
            LstIslandDevices.SelectedItem = ((IEnumerable<IslandDeviceRow>)LstIslandDevices.ItemsSource)
                .FirstOrDefault(r => r.Device?.Id == selected);
        TxtIslandNoDevices.Text = devices.Count == 0 ? Localization.Get("Island_NoDevices") : "";
    }

    /// <summary>Mirror pairing/device changes made through SettingsService back into the working copy.</summary>
    private void SyncIslandStateFromService()
    {
        var s = _service.Current;
        _vm.Working.IslandApiAllowLan = s.IslandApiAllowLan;
        _vm.Working.IslandApiLanToken = s.IslandApiLanToken;
        _vm.Working.IslandApiPairingCode = s.IslandApiPairingCode;
        _vm.Working.IslandApiPairingExpiresAt = s.IslandApiPairingExpiresAt;
        _vm.Working.IslandApiPairedDevices = s.IslandApiPairedDevices
            .Select(d => new IslandPairedDevice
            {
                Id = d.Id, Name = d.Name, TokenHash = d.TokenHash,
                CreatedAt = d.CreatedAt, LastSeenAt = d.LastSeenAt, LastAddress = d.LastAddress,
            })
            .ToList();
        _lastAppliedJson = SettingsService.Serialize(_vm.Working);
        _islandDeviceSignature = "";
        UpdateIslandLanState();
        UpdateIslandPairStatus();
        RefreshIslandDevices();
    }

    private void IslandPairCode_Click(object sender, RoutedEventArgs e)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1000000).ToString("D6");
        _service.Update(s =>
        {
            s.IslandApiPairingCode = code;
            s.IslandApiPairingExpiresAt = DateTime.Now.AddMinutes(5);
        });
        SyncIslandStateFromService();
    }

    private void IslandRemoveDevice_Click(object sender, RoutedEventArgs e)
    {
        if (LstIslandDevices.SelectedItem is not IslandDeviceRow row || row.Device is null) return;
        if (MessageBox.Show(this, Localization.Get("Island_RemoveDevice") + "?\n" + row.Display,
                "WinIslands", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var id = row.Device.Id;
        _service.Update(s => s.IslandApiPairedDevices.RemoveAll(d => d.Id == id));
        SyncIslandStateFromService();
    }

    private void IslandGenerateToken_Click(object sender, RoutedEventArgs e)
    {
        _vm.Working.IslandApiLanToken = IslandApiServer.GenerateToken();
        _vm.Save();
        _lastAppliedJson = SettingsService.Serialize(_vm.Working);
        TxtIslandLanToken.Text = _vm.Working.IslandApiLanToken;
    }

    private void IslandCopyToken_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(_vm.Working.IslandApiLanToken ?? ""); } catch { }
    }

    private void IslandCopyLan_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(TxtIslandLanAddress.Text); } catch { }
    }

    /// <summary>应用窗口配色：实色背景、圆角与明暗主题调色板。</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var dark = _service.Current.Theme switch
        {
            WinIslands.Services.ThemeMode.Light => false,
            WinIslands.Services.ThemeMode.Dark => true,
            _ => ThemeHelper.IsSystemDark(),
        };
        WindowEffects.ApplyDarkMode(hwnd, dark);
        ApplyPalette(dark);
    }

    private void ApplyPalette(bool dark)
    {
        var accent = ThemeHelper.ParseColor(_service.Current.AccentColor, Color.FromRgb(0x00, 0x7A, 0xFF));
        void Add(string key, Brush b) { b.Freeze(); Resources[key] = b; }

        if (dark)
        {
            // Apple 深色语义色：分组背景 #1C1C1E，卡片 #2C2C2E，分隔线低对比。
            Add("WindowBgBrush", new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)));
            Add("WindowBorderBrush", new SolidColorBrush(Color.FromArgb(0x8C, 0x54, 0x54, 0x58)));
            Add("PopupBgBrush", new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E)));
            Add("CardBgBrush", new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E)));
            Add("ControlBgBrush", new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E)));
            Add("FieldBgBrush", new SolidColorBrush(Color.FromArgb(0x3D, 0x78, 0x78, 0x80)));
            Add("TextPrimaryBrush", new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)));
            Add("TextSecondaryBrush", new SolidColorBrush(Color.FromArgb(0x99, 0xEB, 0xEB, 0xF5)));
            Add("HoverBrush", new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)));
            Add("ControlBorderBrush", new SolidColorBrush(Color.FromArgb(0xA6, 0x54, 0x54, 0x58)));
            Add("TrackBrush", new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)));
            Add("ScrollTrackBrush", new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)));
            Add("ScrollThumbBrush", new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)));
            Add("SidebarBrush", new SolidColorBrush(Color.FromArgb(0x00, 0x00, 0x00, 0x00)));
            Add("NavSelectedBrush", new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));
            Add("GlassOuterRimBrush", new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)));
            Add("GlassBorderBrush", new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)));
        }
        else
        {
            // Apple 浅色语义色：分组背景 #F2F2F7，卡片纯白，蓝 #007AFF 作唯一强调色。
            Add("WindowBgBrush", new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF7)));
            Add("WindowBorderBrush", new SolidColorBrush(Color.FromArgb(0x2E, 0x3C, 0x3C, 0x43)));
            Add("PopupBgBrush", new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)));
            Add("CardBgBrush", new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)));
            Add("ControlBgBrush", new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)));
            Add("FieldBgBrush", new SolidColorBrush(Color.FromArgb(0x1F, 0x78, 0x78, 0x80)));
            Add("TextPrimaryBrush", new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x1F)));
            Add("TextSecondaryBrush", new SolidColorBrush(Color.FromArgb(0xBA, 0x3C, 0x3C, 0x43)));
            Add("HoverBrush", new SolidColorBrush(Color.FromArgb(0x0D, 0x00, 0x00, 0x00)));
            Add("ControlBorderBrush", new SolidColorBrush(Color.FromArgb(0x2E, 0x3C, 0x3C, 0x43)));
            Add("TrackBrush", new SolidColorBrush(Color.FromArgb(0x29, 0x00, 0x00, 0x00)));
            Add("ScrollTrackBrush", new SolidColorBrush(Color.FromArgb(0x14, 0x00, 0x00, 0x00)));
            Add("ScrollThumbBrush", new SolidColorBrush(Color.FromArgb(0x47, 0x00, 0x00, 0x00)));
            Add("SidebarBrush", new SolidColorBrush(Color.FromArgb(0x00, 0x00, 0x00, 0x00)));
            Add("NavSelectedBrush", new SolidColorBrush(Color.FromArgb(0x0F, 0x00, 0x00, 0x00)));
            Add("GlassOuterRimBrush", new SolidColorBrush(Color.FromArgb(0x0F, 0x00, 0x00, 0x00)));
            Add("GlassBorderBrush", new SolidColorBrush(Color.FromArgb(0x1A, 0x00, 0x00, 0x00)));
        }

        Add("AccentBrush", new SolidColorBrush(accent));
        Add("AccentSoftBrush", new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B)));

        // 分层窗口（AllowsTransparency）：窗口本身必须透明，底色由根边框或玻璃图层来画。
        Background = Brushes.Transparent;
        ApplyWindowSurface();

        // 主题切换后材质染色要跟着换（窗口还没 Loaded 时等 Loaded 里的首次刷新）。
        if (IsLoaded) RefreshLiquidGlass();

        // 根治文字颜色：Window.Foreground 的 DynamicResource 在属性继承链上可能不刷新，
        // 导致深色模式下继承了默认黑色前景的文字看不清。资源构建完成后直接写入确定的前景色
        // （深色主题=白 #FFFFFF，浅色主题=深 #1D1D1F），所有依赖继承的文本立即生效。
        Foreground = (Brush)Resources["TextPrimaryBrush"];
    }

    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { /* ignore */ }
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>左侧导航对应的本地化键（与 TabItem 顺序一致，用于页标题）。</summary>
    private static readonly string[] NavKeys =
    {
        "Settings_General", "Settings_QuickActions", "Settings_Appearance", "Settings_Components", "Settings_Plugins", "Settings_Pages", "Settings_Media",
        "Settings_Island", "Settings_Update", "Settings_Dnd", "Settings_Notifications", "Settings_About",
        "Settings_Dock", "Settings_MenuBar",
    };

    // 左侧导航现在带分组标题（不可选 ListBoxItem），不能再假设 SelectedIndex == MainTabs.SelectedIndex。
    // 每个可导航项用 Tag 记录它对应的 TabItem 索引；分组标题没有 Tag。
    private static int NavTabIndexOf(object? item)
        => item is ListBoxItem li && li.Tag is not null && int.TryParse(li.Tag.ToString(), out var idx) ? idx : -1;

    private void SelectNavForTab(int tabIndex)
    {
        if (NavList is null || tabIndex < 0) return;
        foreach (var entry in NavList.Items)
        {
            if (NavTabIndexOf(entry) == tabIndex)
            {
                if (!ReferenceEquals(NavList.SelectedItem, entry)) NavList.SelectedItem = entry;
                return;
            }
        }
    }

    /// <summary>按稳定键切换设置页（Dock / 菜单栏 / 插件 / 关于等入口用）。</summary>
    internal void ShowTab(string key)
    {
        if (MainTabs is null) return;
        TabItem? tab = (key ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "general" => TabGeneral,
            "quick" => TabQuick,
            "appearance" => TabAppearance,
            "components" => TabComponents,
            "plugins" or "plugin" => TabPlugins,
            "pages" => TabPages,
            "media" => TabMedia,
            "island" or "api" => TabIsland,
            "update" => TabUpdate,
            "dnd" => TabDnd,
            "notifications" or "rules" => TabRules,
            "about" => TabAbout,
            "dock" => TabDock,
            "menubar" or "menu-bar" => TabMenuBar,
            _ => null,
        };
        if (tab is not null) MainTabs.SelectedItem = tab;
    }

    /// <summary>左侧导航选中 → 同步切换右侧页面。</summary>
    private void NavList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // 防御：XAML 解析期间 MainTabs 可能尚未初始化完成
        if (MainTabs is null || MainTabs.Items.Count == 0) return;
        var idx = NavTabIndexOf(NavList.SelectedItem);
        if (idx >= 0 && idx < MainTabs.Items.Count)
        {
            if (MainTabs.SelectedIndex != idx) MainTabs.SelectedIndex = idx;
        }
        else if (MainTabs.SelectedIndex >= 0)
        {
            // 分组标题不可选；若键盘/焦点把选中项落到标题上，恢复为当前页对应的导航项。
            SelectNavForTab(MainTabs.SelectedIndex);
        }
    }

    /// <summary>右侧页面切换 → 同步左侧导航高亮，并更新页标题。</summary>
    private void MainTabs_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // 防御：XAML 解析期间 NavList 可能尚未初始化完成
        if (NavList is null) return;
        var idx = MainTabs.SelectedIndex;
        if (idx >= 0) SelectNavForTab(idx);
        UpdatePageTitle();
    }

    /// <summary>把页标题更新为当前分类名。</summary>
    private void UpdatePageTitle()
    {
        var idx = MainTabs.SelectedIndex;
        if (idx < 0 || idx >= NavKeys.Length) return;
        PageTitle.Text = Localization.Get(NavKeys[idx]);
        PageSubtitle.Text = string.Empty;
    }

    /// <summary>各设置页的搜索别名（中英文都保留，切换语言后仍可检索）。</summary>
    private static readonly string[][] SearchAliases =
    {
        new[] { "通用", "语言", "开机", "自启", "隐藏", "双击", "中键", "快捷键", "低电量", "充电", "general", "language", "startup", "autostart", "hide", "hotkey", "battery" },
        new[] { "快捷操作", "启动器", "launcher", "搜索", "quick actions", "search" },
        new[] { "外观", "主题", "颜色", "透明度", "尺寸", "位置", "预设", "自动隐藏", "appearance", "theme", "color", "opacity", "size", "position", "preset", "glass" },
        new[] { "组件", "时间", "日期", "天气", "cpu", "内存", "gpu", "网络", "电量", "键盘", "components", "clock", "date", "weather", "memory", "network", "keyboard" },
        new[] { "插件", "plugin", "plugins", "扩展", "extension" },
        new[] { "页面", "排序", "隐藏页面", "pages", "order", "page order" },
        new[] { "媒体", "播放器", "来源", "smtc", "cider", "专辑", "媒体信息", "媒体信息展示", "封面", "进度条", "控制按钮", "media", "player", "source", "album", "media info", "artwork", "cover", "progress", "controls" },
        new[] { "上岛", "api", "推送", "http", "island", "push" },
        new[] { "更新", "update", "版本", "version", "channel", "更新通道" },
        new[] { "勿扰", "免打扰", "静音", "白名单", "起止时间", "dnd", "do not disturb", "quiet hours", "allowlist", "focus" },
        new[] { "通知", "免打扰", "规则", "dnd", "勿扰", "notifications", "notification", "rules", "do not disturb" },
        new[] { "关于", "about", "致谢", "diagnostics", "诊断", "日志", "logs" },
        new[] { "dock", "程序坞", "图标", "图标大小", "放大", "倍率", "自动隐藏", "固定", "应用", "icon", "magnification", "autohide", "pinned" },
        new[] { "菜单栏", "状态栏", "顶栏", "menu bar", "menubar", "状态", "时钟", "时间", "日期", "电量", "网络", "clock", "battery", "network" },
    };

    private readonly List<SettingsSearchEntry> _searchEntries = new();
    private readonly Dictionary<string, FrameworkElement> _searchTargets = new(StringComparer.Ordinal);
    private IReadOnlyList<SettingsSearchMatch> _searchHits = Array.Empty<SettingsSearchMatch>();
    private IReadOnlyList<SettingsSearchRow> _searchRows = Array.Empty<SettingsSearchRow>();
    private bool _searchIndexDirty = true;

    private sealed record SettingsSearchRow(string Display, SettingsSearchMatch? Match);

    private void SettingsSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        RunSettingsSearch(TxtSettingsSearch?.Text, openPopup: true);
    }

    private void SettingsSearch_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        RefreshSearchHint(TxtSettingsSearch?.Text);
    }

    private void SettingsSearch_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        RefreshSearchHint(TxtSettingsSearch?.Text);
    }

    /// <summary>空且未聚焦时才显示占位文字，避免光标与提示文字重叠。</summary>
    private void RefreshSearchHint(string? text)
    {
        if (TxtSettingsSearchHint is null || TxtSettingsSearch is null) return;
        var empty = string.IsNullOrWhiteSpace(text);
        TxtSettingsSearchHint.Visibility = empty && !TxtSettingsSearch.IsKeyboardFocusWithin
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void SettingsSearch_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (TxtSettingsSearchHint is null || TxtSettingsSearch is null) return;

        if (e.Key == Key.Escape)
        {
            TxtSettingsSearch.Text = string.Empty;
            if (SettingsSearchPopup is not null) SettingsSearchPopup.IsOpen = false;
            e.Handled = true;
            return;
        }

        if (SettingsSearchResults is null || _searchRows.Count == 0) return;

        if (e.Key is Key.Down or Key.Up)
        {
            var delta = e.Key == Key.Down ? 1 : -1;
            var current = SettingsSearchResults.SelectedIndex;
            var next = current < 0 ? 0 : Math.Clamp(current + delta, 0, _searchRows.Count - 1);
            SettingsSearchResults.SelectedIndex = next;
            SettingsSearchResults.ScrollIntoView(_searchRows[next]);
            if (SettingsSearchPopup is not null) SettingsSearchPopup.IsOpen = true;
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter) return;

        var index = SettingsSearchResults.SelectedIndex;
        if (index < 0) index = 0;
        if (index >= _searchHits.Count) return;
        NavigateToSearchHit(_searchHits[index]);
        e.Handled = true;
    }

    private void SettingsSearchResults_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (SettingsSearchResults is null) return;
        var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (item is null) return;
        var index = SettingsSearchResults.ItemContainerGenerator.IndexFromContainer(item);
        if (index < 0 || index >= _searchHits.Count) return;
        SettingsSearchPopup.IsOpen = false;
        NavigateToSearchHit(_searchHits[index]);
        e.Handled = true;
    }

    private void RunSettingsSearch(string? text, bool openPopup)
    {
        if (TxtSettingsSearchHint is null) return;
        var query = (text ?? string.Empty).Trim();
        RefreshSearchHint(query);

        if (query.Length == 0)
        {
            _searchHits = Array.Empty<SettingsSearchMatch>();
            _searchRows = Array.Empty<SettingsSearchRow>();
            if (SettingsSearchResults is not null) SettingsSearchResults.ItemsSource = null;
            if (SettingsSearchPopup is not null) SettingsSearchPopup.IsOpen = false;
            if (PageSubtitle is not null) PageSubtitle.Text = string.Empty;
            return;
        }

        EnsureSearchIndex();
        _searchHits = SettingsSearchMatcher.Search(_searchEntries, query, 12);
        _searchRows = _searchHits.Count == 0
            ? new[] { new SettingsSearchRow(Localization.Get("Settings_SearchNoResults"), null) }
            : _searchHits.Select(m => new SettingsSearchRow(FormatSearchRow(m), m)).ToArray();

        if (SettingsSearchResults is not null)
        {
            SettingsSearchResults.ItemsSource = _searchRows;
            SettingsSearchResults.SelectedIndex = _searchHits.Count > 0 ? 0 : -1;
        }

        if (PageSubtitle is not null)
        {
            PageSubtitle.Text = _searchHits.Count > 0
                ? string.Format(Localization.Get("Settings_SearchResults"), _searchHits.Count)
                : Localization.Get("Settings_SearchNoResults");
        }

        if (openPopup && SettingsSearchPopup is not null) SettingsSearchPopup.IsOpen = true;
    }

    private static string FormatSearchRow(SettingsSearchMatch match)
    {
        var tab = match.Entry.TabTitle;
        var label = match.Entry.Label;
        return string.Equals(tab, label, StringComparison.CurrentCultureIgnoreCase)
            ? label
            : string.Concat(tab, " · ", label);
    }

    private void NavigateToSearchHit(SettingsSearchMatch match)
    {
        var entry = match.Entry;
        if (entry.TabIndex >= 0 && entry.TabIndex < MainTabs.Items.Count)
        {
            MainTabs.SelectedIndex = entry.TabIndex;
            SelectNavForTab(entry.TabIndex);
        }

        if (SettingsSearchPopup is not null) SettingsSearchPopup.IsOpen = false;
        if (PageSubtitle is not null)
            PageSubtitle.Text = string.Format(Localization.Get("Settings_SearchLocated"), entry.Label);

        if (!_searchTargets.TryGetValue(SearchTargetKey(entry.TabIndex, entry.Label), out var target)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            try
            {
                target.BringIntoView();
                if (target is Control { Focusable: true } control) control.Focus();
            }
            catch { /* 目标控件已卸载时忽略 */ }
        }));
    }

    private void EnsureSearchIndex()
    {
        if (!_searchIndexDirty || MainTabs is null) return;
        _searchIndexDirty = false;
        _searchEntries.Clear();
        _searchTargets.Clear();

        for (var i = 0; i < MainTabs.Items.Count && i < NavKeys.Length; i++)
        {
            if (MainTabs.Items[i] is not TabItem tab || tab.Content is not DependencyObject root) continue;
            var tabTitle = GetTabTitle(tab, i);
            var aliases = i < SearchAliases.Length ? string.Join(' ', SearchAliases[i]) : string.Empty;
            CollectSearchableElements(root, i, tabTitle, aliases);
        }
    }

    private void CollectSearchableElements(DependencyObject root, int tabIndex, string tabTitle, string aliases)
    {
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var node in EnumerateLogicalTree(root))
        {
            var label = string.Empty;
            FrameworkElement? target = null;

            switch (node)
            {
                case TextBlock textBlock when !string.IsNullOrEmpty(textBlock.Name)
                                                && textBlock.Name.StartsWith("Lbl", StringComparison.Ordinal)
                                                && !IsSearchNoise(textBlock.Name):
                    label = textBlock.Text;
                    target = textBlock;
                    break;
                case CheckBox checkBox:
                    label = GetContentText(checkBox.Content);
                    target = checkBox;
                    break;
                case RadioButton radioButton:
                    label = GetContentText(radioButton.Content);
                    target = radioButton;
                    break;
                case Button button:
                    label = GetContentText(button.Content);
                    target = button;
                    break;
            }

            label = CleanSearchLabel(label);
            if (label.Length < 2 || label.Length > 120 || !seen.Add(label)) continue;
            _searchEntries.Add(new SettingsSearchEntry(tabIndex, tabTitle, label, aliases));
            _searchTargets[SearchTargetKey(tabIndex, label)] = target!;
        }
    }

    private static IEnumerable<DependencyObject> EnumerateLogicalTree(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject dependencyObject) continue;
            foreach (var descendant in EnumerateLogicalTree(dependencyObject))
                yield return descendant;
        }
    }

    private static string GetTabTitle(TabItem tab, int index)
    {
        var title = CleanSearchLabel(GetContentText(tab.Header));
        if (title.Length == 0 && index < NavKeys.Length) title = Localization.Get(NavKeys[index]);
        return title;
    }

    private static string GetContentText(object? content)
    {
        return content switch
        {
            null => string.Empty,
            string text => text,
            AccessText accessText => accessText.Text,
            TextBlock textBlock => textBlock.Text,
            ContentControl contentControl => GetContentText(contentControl.Content),
            _ => string.Empty,
        };
    }

    private static string CleanSearchLabel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return string.Join(' ', value
            .Replace("&", string.Empty, StringComparison.Ordinal)
            .Replace("_", " ", StringComparison.Ordinal)
            .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsSearchNoise(string name)
    {
        return name.Contains("Hint", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Note", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Status", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Subtitle", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Error", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Description", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Tip", StringComparison.OrdinalIgnoreCase);
    }

    private static string SearchTargetKey(int tabIndex, string label) => tabIndex + "\u001f" + label;


    /// <summary>恢复出厂默认值（保留界面语言与已完成的引导标记）。</summary>
    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        var en = !Localization.IsChinese;
        var message = en
            ? "Restore all settings to their factory defaults?\n\nThe interface language is kept."
            : "确定要把所有设置恢复为默认值吗？\n\n界面语言会保留。";
        if (MessageBox.Show(this, message, "WinIslands", MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes)
            return;

        try
        {
            var language = _vm.Working.Language;
            _vm.Working.ResetToDefaults(language);
            DataContext = null;
            DataContext = _vm;
            _vm.RebuildDockPinnedRows();
            if (TxtMailPass is not null) TxtMailPass.Password = _vm.Working.MailPassword;
            InitAudioOutput();
            InitCardStyle();
            ApplyLocalization();
            _vm.Save();
            RefreshPluginList();
            PageSubtitle.Text = en ? "Settings restored to defaults." : "已恢复默认设置。";
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Reset settings failed: {ex.Message}");
            MessageBox.Show(this, ex.Message, "WinIslands", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>刷新勿扰状态提示与快捷按钮文案。</summary>
    private void UpdateDndStatus()
    {
        if (TxtDndStatus is null || _vm?.Working is null) return;
        var en = !Localization.IsChinese;
        var active = DoNotDisturb.IsActive(_vm.Working);
        var mode = _vm.Working.DoNotDisturbManual
            ? (en ? "Manual" : "手动")
            : _vm.Working.DoNotDisturbEnabled
                ? (en ? "Scheduled" : "定时")
                : (en ? "Off" : "关闭");
        TxtDndStatus.Text = (en ? "Current: " : "当前：") + mode + (active ? (en ? " (active)" : "（生效中）") : string.Empty);
        if (BtnDndNow is not null)
            BtnDndNow.Content = active
                ? (en ? "Turn off manual DND" : "关闭手动勿扰")
                : (en ? "Turn on DND now" : "立即开启勿扰");
    }

    private void DndOption_Changed(object sender, RoutedEventArgs e) => UpdateDndStatus();

    private void DndNow_Click(object sender, RoutedEventArgs e)
    {
        _vm.Working.DoNotDisturbManual = !_vm.Working.DoNotDisturbManual;
        UpdateDndStatus();
    }

    // ?? ??????? ??????????????????????????????????????????
    private void Hotkey_TextChanged(object sender, TextChangedEventArgs e) => UpdateHotkeyConflictHint();

    /// <summary>???????????????????????????????</summary>
    private void UpdateHotkeyConflictHint()
    {
        if (TxtHotkeyConflict is null || _vm?.Working is null) return;
        var bindings = new (string Action, string Gesture)[]
        {
            (Localization.Get("General_HotkeyToggle"), _vm.Working.HotkeyToggleVisible),
            (Localization.Get("General_HotkeyPlayPause"), _vm.Working.HotkeyPlayPause),
            (Localization.Get("General_HotkeyNext"), _vm.Working.HotkeyNext),
            (Localization.Get("General_HotkeyPrev"), _vm.Working.HotkeyPrev),
            (Localization.Get("General_HotkeyExpand"), _vm.Working.HotkeyExpand),
        };
        var conflicts = HotkeyConflictDetector.FindConflicts(bindings);
        var invalid = HotkeyConflictDetector.FindInvalid(bindings);
        var parts = new List<string>();
        if (conflicts.Count > 0)
            parts.Add(string.Format(Localization.Get("General_HotkeyConflict"), string.Join(", ", conflicts)));
        if (invalid.Count > 0)
            parts.Add(string.Format(Localization.Get("General_HotkeyInvalid"), string.Join(", ", invalid)));
        TxtHotkeyConflict.Text = string.Join("  ", parts);
        TxtHotkeyConflict.Visibility = parts.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ?? ?????????/?? ?????????????????????????????????
    private void TestNotification_Click(object sender, RoutedEventArgs e)
    {
        if (_island is null) return;
        if (DoNotDisturb.IsActive(_vm.Working))
        {
            MessageBox.Show(this, Localization.Get("Notify_TestBlocked"), Localization.Get("Settings_Rules"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _island.ShowEventCard("settings:test-notification",
            Localization.Get("Notify_TestTitle"),
            Localization.Get("Notify_TestBody"),
            "\uE7E7", "info", 5);
    }

    private async void ExportNotificationRules_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new SaveFileDialog
            {
                Title = Localization.Get("Notify_ExportTitle"),
                FileName = "WinIslands-NotificationRules.json",
                DefaultExt = ".json",
                Filter = "JSON (*.json)|*.json|All files (*.*)|*.*",
            };
            if (dialog.ShowDialog(this) != true) return;
            var dto = new NotificationRulesFile
            {
                FilterMode = _vm.Working.NotificationAppFilterMode.ToString(),
                Apps = new List<string>(_vm.Working.NotificationAppFilters ?? new List<string>()),
                DndScheduleEnabled = _vm.Working.DoNotDisturbEnabled,
                DndManual = _vm.Working.DoNotDisturbManual,
                DndStartHour = _vm.Working.DoNotDisturbStartHour,
                DndEndHour = _vm.Working.DoNotDisturbEndHour,
                DndStartMinute = _vm.Working.DoNotDisturbStartMinute,
                DndEndMinute = _vm.Working.DoNotDisturbEndMinute,
                DndAllowlist = new List<string>(_vm.Working.DnDAllowlist ?? new List<string>()),
            };
            await File.WriteAllTextAsync(dialog.FileName, JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true }));
            TxtNotificationRulesHint.Text = Localization.Get("Notify_RulesExported");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Notification rules export failed: {ex.Message}");
            MessageBox.Show(this, ex.Message, Localization.Get("Settings_Rules"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void ImportNotificationRules_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = Localization.Get("Notify_ImportTitle"),
                Filter = "JSON (*.json)|*.json|All files (*.*)|*.*",
            };
            if (dialog.ShowDialog(this) != true) return;
            var dto = JsonSerializer.Deserialize<NotificationRulesFile>(
                await File.ReadAllTextAsync(dialog.FileName),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (dto is null || dto.Version is < 1 or > 1)
                throw new InvalidDataException(Localization.Get("Notify_RulesInvalid"));

            var mode = Enum.TryParse<NotificationAppFilterMode>(dto.FilterMode, ignoreCase: true, out var parsed)
                ? parsed
                : NotificationAppFilterMode.All;
            var apps = (dto.Apps ?? new List<string>())
                .Select(a => (a ?? string.Empty).Trim())
                .Where(a => a.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(500)
                .ToList();

            _vm.Working.NotificationAppFilterMode = mode;
            _vm.NotificationAppFiltersText = string.Join(Environment.NewLine, apps);
            _vm.Working.DoNotDisturbEnabled = dto.DndScheduleEnabled;
            _vm.Working.DoNotDisturbManual = dto.DndManual;
            _vm.Working.DoNotDisturbStartHour = Math.Clamp(dto.DndStartHour, 0, 23);
            _vm.Working.DoNotDisturbEndHour = Math.Clamp(dto.DndEndHour, 0, 23);
            _vm.Working.DoNotDisturbStartMinute = Math.Clamp(dto.DndStartMinute, 0, 55);
            _vm.Working.DoNotDisturbEndMinute = Math.Clamp(dto.DndEndMinute, 0, 55);
            _vm.Working.DnDAllowlist = (dto.DndAllowlist ?? new List<string>())
                .Select(a => (a ?? string.Empty).Trim())
                .Where(a => a.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(200)
                .ToList();

            // AppSettings ??????? DataContext ????????????
            var dc = DataContext;
            DataContext = null;
            DataContext = dc;
            UpdateDndStatus();
            UpdateHotkeyConflictHint();
            _vm.Save();
            TxtNotificationRulesHint.Text = Localization.Get("Notify_RulesImported");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Notification rules import failed: {ex.Message}");
            MessageBox.Show(this, ex.Message, Localization.Get("Settings_Rules"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Notification rules file schema (version 1).</summary>
    private sealed class NotificationRulesFile
    {
        public int Version { get; set; } = 1;
        public string FilterMode { get; set; } = "All";
        public List<string> Apps { get; set; } = new();
        public bool DndScheduleEnabled { get; set; }
        public bool DndManual { get; set; }
        public int DndStartHour { get; set; } = 22;
        public int DndEndHour { get; set; } = 8;
        public int DndStartMinute { get; set; }
        public int DndEndMinute { get; set; }
        public List<string> DndAllowlist { get; set; } = new();
    }

    /// <summary>插件依赖提示：检测 PowerShell 7 是否可用。</summary>
    private void UpdatePluginDependencyHint()
    {
        if (TxtPluginDependencyHint is null) return;
        var hasPwsh = false;
        try
        {
            var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            hasPwsh = path.Split(';', StringSplitOptions.RemoveEmptyEntries).Any(dir =>
            {
                try { return File.Exists(Path.Combine(dir.Trim(), "pwsh.exe")); }
                catch { return false; }
            });
        }
        catch { /* ignore */ }

        TxtPluginDependencyHint.Text = !Localization.IsChinese
            ? (hasPwsh
                ? "Dependency check: PowerShell 7 detected."
                : "Dependency check: PowerShell 7 not found; .ps1 plugins fall back to Windows PowerShell 5.1.")
            : (hasPwsh
                ? "依赖检查：已检测到 PowerShell 7。"
                : "依赖检查：未检测到 PowerShell 7，.ps1 插件将回退到 Windows PowerShell 5.1。");
    }

    /// <summary>手动拖动尺寸滑杆时，若该尺寸处于"自动调整"状态则自动关闭自动调整（自动/手动二选一）。</summary>
    private void SizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_sizeSlidersInitialized || sender is not Slider s || s.Tag is not string key) return;
        switch (key)
        {
            case "CompactWidth": if (_vm.Working.CompactWidthAuto) _vm.Working.CompactWidthAuto = false; break;
            case "CompactHeight": if (_vm.Working.CompactHeightAuto) _vm.Working.CompactHeightAuto = false; break;
            case "ExpandedWidth": if (_vm.Working.ExpandedWidthAuto) _vm.Working.ExpandedWidthAuto = false; break;
            case "ExpandedHeight": if (_vm.Working.MaxExpandedHeightAuto) _vm.Working.MaxExpandedHeightAuto = false; break;
        }
    }
    // ── Dock 设置页：固定应用列表 ─────────────────────────────

    private void DockAddApp_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Localization.Get("Dock_AddAppTitle"),
            Filter = Localization.Get("Dock_AppFilter"),
            Multiselect = true,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        var any = false;
        foreach (var file in dialog.FileNames) any |= _vm.AddDockPinnedApp(file);
        if (any) AutoApply();
    }

    private void DockRemoveApp_Click(object sender, RoutedEventArgs e)
    {
        if (DockPinnedList?.SelectedItem is not DockAppRow row) return;
        if (_vm.RemoveDockPinnedApp(row.Path)) AutoApply();
    }

    private void DockResetApps_Click(object sender, RoutedEventArgs e)
    {
        _vm.ResetDockPinnedApps();
        AutoApply();
    }

    /// <summary>
    /// 把 Windows 原生任务栏的固定应用顺序同步到 Dock 固定列表：
    /// 只读 Taskband 的固定项（不含仅因运行而出现在任务栏上的按钮）。
    /// </summary>
    private void DockSyncTaskbar_Click(object sender, RoutedEventArgs e)
    {
        var zh = (Localization.CurrentLanguage ?? "zh-CN").StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        var pins = WindowsTaskbarPins.ReadPinnedApps();
        if (pins.Count == 0)
        {
            MessageBox.Show(this,
                zh ? "没有读到 Windows 任务栏的固定应用（可能任务栏上没有固定应用）。" : "No pinned apps were found on the Windows taskbar.",
                "WinIslands", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var merged = WindowsTaskbarPins.MergePinnedOrder(_vm.Working.DockPinnedApps, pins, out var synced, out var skipped);
        _vm.Working.DockPinnedApps = merged;
        _vm.Working.DockRecentApps = (_vm.Working.DockRecentApps ?? new List<string>())
            .Where(p => !merged.Any(m => string.Equals(
                (m ?? string.Empty).Trim().Trim('"'), (p ?? string.Empty).Trim().Trim('"'), StringComparison.OrdinalIgnoreCase)))
            .ToList();
        _vm.RebuildDockPinnedRows();
        AutoApply();

        var msg = zh
            ? $"已按 Windows 任务栏的固定顺序同步 {synced} 个固定应用。\nDock 原有、但未固定在任务栏上的应用保留在后面。"
            : $"Synced {synced} pinned app(s) in Windows taskbar order.\nDock-only pins are kept after them.";
        if (skipped.Count > 0)
        {
            var names = string.Join(zh ? "、" : ", ", skipped.Take(8));
            msg += zh
                ? $"\n\n以下 {skipped.Count} 个任务栏固定项暂时无法加入 Dock：{names}{(skipped.Count > 8 ? "…" : "")}"
                : $"\n\n{skipped.Count} pinned taskbar item(s) could not be added to the Dock: {names}{(skipped.Count > 8 ? "…" : "")}";
        }
        MessageBox.Show(this, msg, "WinIslands", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Refresh all hardcoded labels from the localization tables.</summary>
    private void ApplyLocalization()
    {
        Title = Localization.Get("Settings_Title");
        TabGeneral.Header = Localization.Get("Settings_General");
        TabQuick.Header = Localization.Get("Settings_QuickActions");
        ChkQuickActions.Content = Localization.Get("QuickActions_Enable");
        TxtQuickHint.Text = Localization.Get("QuickActions_Hint");
        TabAppearance.Header = Localization.Get("Settings_Appearance");
        TabMedia.Header = Localization.Get("Settings_Media");
        LblMediaInfoSection.Text = Localization.Get("Settings_MediaInfo");
        ChkShowMediaInfo.Content = Localization.Get("MediaInfo_Show");
        LblExpandedSections.Text = Localization.Get("MediaInfo_ExpandedSections");
        ChkExpandedArtTitle.Content = Localization.Get("MediaInfo_ArtTitle");
        ChkExpandedProgress.Content = Localization.Get("MediaInfo_Progress");
        ChkExpandedControls.Content = Localization.Get("MediaInfo_Controls");
        ChkExpandedLyrics.Content = Localization.Get("MediaInfo_Lyrics");
        TxtMediaInfoNote.Text = Localization.Get("MediaInfo_Note");
        LblCardStyle.Text = Localization.Get("MediaInfo_CardStyle");
        if (CboCardStyle is not null)
        {
            var prev = CboCardStyle.SelectedValue as string;
            InitCardStyle();
            CboCardStyle.SelectedValue = prev ?? _vm.Working.ExpandedCardStyle;
        }

        TabComponents.Header = Localization.Get("Settings_Components");
        TxtCompNote.Text = Localization.Get("Comp_Note");
        TabPlugins.Header = Localization.Get("Settings_Plugins");
        LblPluginsIntro.Text = Localization.Get("Plugins_Intro");
        BtnInstallPluginFile.Content = Localization.Get("Plugins_InstallFromFile");
        BtnSegInstalled.Content = Localization.Get("Plugins_Installed");
        BtnSegMarket.Content = Localization.Get("Plugins_Market");
        BtnOpenPluginFolder.Content = Localization.Get("Plugins_OpenFolder");
        BtnOpenPluginGuide.Content = Localization.Get("Plugins_OpenGuide");
        BtnReloadPlugins.Content = Localization.Get("Plugins_Reload");
        TxtPluginsHint.Text = Localization.Get("Plugins_Hint");
        RefreshPluginList();
        LblCompOrder.Text = Localization.Get("Comp_OrderHint");
        LblCiderSection.Text = Localization.Get("Settings_Cider");
        TabAbout.Header = Localization.Get("Settings_About");
        TabDnd.Header = Localization.Get("Settings_Dnd");
        TxtDndIntro.Text = Localization.Get("Settings_DndIntro");
        LblNotifyDevicesGroup.Text = Localization.Get("Settings_NotifyDevicesGroup");
        LblNotifySystemGroup.Text = Localization.Get("Settings_NotifySystemGroup");
        LblNotifyFeedsGroup.Text = Localization.Get("Settings_NotifyFeedsGroup");
        TabIsland.Header = Localization.Get("Settings_Island");
        TabRules.Header = Localization.Get("Settings_Notifications");
        LblNotificationsIntro.Text = Localization.Get("Notifications_Intro");
        LblNotificationMode.Text = Localization.Get("Notifications_Mode");
        LblNotificationApps.Text = Localization.Get("Notifications_Apps");
        TxtNotificationAppsHint.Text = Localization.Get("Notifications_AppsHint");
        ChkNotificationTakeover.Content = Localization.Get("Notifications_Takeover");
        LblNotificationTimeout.Text = Localization.Get("Notifications_Timeout");
        LblNotificationQueue.Text = Localization.Get("Notifications_Queue");
        ChkNotificationFold.Content = Localization.Get("Notifications_Fold");
        ChkNotificationDebounce.Content = Localization.Get("Notifications_Debounce");
        ChkCopyToast.Content = Localization.Get("Clipboard_Toast");
        BtnTestNotification.Content = Localization.Get("Notify_Test");
        BtnExportNotificationRules.Content = Localization.Get("Notify_Export");
        BtnImportNotificationRules.Content = Localization.Get("Notify_Import");
        TxtNotificationRulesHint.Text = Localization.Get("Notify_RulesHint");
        UpdateHotkeyConflictHint();
        NavGeneral.Text = Localization.Get("Settings_General");
        NavQuick.Text = Localization.Get("Settings_QuickActions");
        NavAppearance.Text = Localization.Get("Settings_Appearance");
        NavComponents.Text = Localization.Get("Settings_Components");
        NavPlugins.Text = Localization.Get("Settings_PluginsManage");
        NavPages.Text = Localization.Get("Settings_Pages");
        TabPages.Header = Localization.Get("Settings_Pages");
        NavMedia.Text = Localization.Get("Settings_Media");
        NavIsland.Text = Localization.Get("Settings_Island");

        NavUpdate.Text = Localization.Get("Settings_Update");
        NavAbout.Text = Localization.Get("Settings_About");
        NavDnd.Text = Localization.Get("Settings_Dnd");
        NavRules.Text = Localization.Get("Settings_Notifications");
        NavGroupIsland.Text = Localization.Get("Settings_GroupIsland");
        NavGroupDock.Text = Localization.Get("Settings_GroupDock");
        NavGroupMenuBar.Text = Localization.Get("Settings_GroupMenuBar");
        NavGroupPlugins.Text = Localization.Get("Settings_GroupPlugins");
        NavDock.Text = Localization.Get("Settings_Dock");
        NavMenuBar.Text = Localization.Get("Settings_MenuBar");
        TabDock.Header = Localization.Get("Settings_Dock");
        TabMenuBar.Header = Localization.Get("Settings_MenuBar");
        TxtDockIntro.Text = Localization.Get("Dock_Intro");
        ChkDockEnabled.Content = Localization.Get("Dock_Enabled");
        ChkDockAutoHide.Content = Localization.Get("Dock_AutoHide");
        ChkDockReserveSpace.Content = Localization.Get("Dock_ReserveSpace");
        ChkDockShowRunning.Content = Localization.Get("Dock_ShowRunning");
        ChkDockShowRecents.Content = Localization.Get("Dock_ShowRecents");
        ChkDockShowAppsEntry.Content = Localization.Get("Dock_ShowAppsEntry");
        ChkDockShowDownloads.Content = Localization.Get("Dock_ShowDownloads");
        ChkDockShowTrash.Content = Localization.Get("Dock_ShowTrash");
        ChkDockBadges.Content = Localization.Get("Dock_Badges");
        ChkDockHideTaskbar.Content = Localization.Get("Dock_HideTaskbar");
        LblDockLookTitle.Text = Localization.Get("Dock_LookTitle");
        LblDockIconSize.Text = Localization.Get("Dock_IconSize");
        LblDockMagnify.Text = Localization.Get("Dock_Magnify");
        LblDockRange.Text = Localization.Get("Dock_Range");
        LblDockSpacing.Text = Localization.Get("Dock_Spacing");
        LblDockBottomMargin.Text = Localization.Get("Dock_BottomMargin");
        TxtDockLookHint.Text = Localization.Get("Dock_LookHint");
        LblDockAppsTitle.Text = Localization.Get("Dock_AppsTitle");
        TxtDockAppsHint.Text = Localization.Get("Dock_AppsHint");
        BtnDockAddApp.Content = Localization.Get("Dock_AddApp");
        BtnDockRemoveApp.Content = Localization.Get("Dock_RemoveApp");
        BtnDockResetApps.Content = Localization.Get("Dock_ResetApps");
        BtnDockSyncTaskbar.Content = Localization.Get("Dock_SyncTaskbar");
        BtnDockSyncTaskbar.ToolTip = Localization.Get("Dock_SyncTaskbarTip");
        TxtMenuBarIntro.Text = Localization.Get("MenuBar_Intro");
        ChkMenuBarEnabled.Content = Localization.Get("MenuBar_Enabled");
        ChkMenuBarTransparent.Content = Localization.Get("MenuBar_Transparent");
        LblMenuBarItemsTitle.Text = Localization.Get("MenuBar_ItemsTitle");
        ChkMenuBarClock.Content = Localization.Get("MenuBar_Clock");
        ChkMenuBarDate.Content = Localization.Get("MenuBar_Date");
        ChkMenuBarBattery.Content = Localization.Get("MenuBar_Battery");
        ChkMenuBarNetwork.Content = Localization.Get("MenuBar_Network");
        LblMenuBarLookTitle.Text = Localization.Get("MenuBar_LookTitle");
        LblMenuBarHeight.Text = Localization.Get("MenuBar_Height");
        LblMenuBarOpacity.Text = Localization.Get("MenuBar_Opacity");
        ChkMenuBarSolid.Content = Localization.Get("MenuBar_Solid");
        TxtMenuBarHint.Text = Localization.Get("MenuBar_Hint");
        UpdatePageTitle();
        ChkIslandApi.Content = Localization.Get("Island_Enabled");
        LblIslandPort.Text = Localization.Get("Island_Port");
        LblIslandToken.Text = Localization.Get("Island_Token");
        LblIslandDuration.Text = Localization.Get("Island_DefaultDuration");
        LblIslandLanTitle.Text = Localization.Get("Island_Lan");
        ChkIslandLan.Content = Localization.Get("Island_Lan");
        LblIslandLanAddress.Text = Localization.Get("Island_LanAddress");
        BtnIslandCopyLan.Content = Localization.Get("Island_Copy");
        LblIslandPairTitle.Text = Localization.Get("Island_PairTitle");
        BtnIslandPairCode.Content = Localization.Get("Island_GenerateCode");
        TxtIslandPairHint.Text = Localization.Get("Island_PairHint");
        LblIslandDevices.Text = Localization.Get("Island_Devices");
        BtnIslandRemoveDevice.Content = Localization.Get("Island_RemoveDevice");
        LblIslandLanToken.Text = Localization.Get("Island_LanToken");
        BtnIslandGenToken.Content = Localization.Get("Island_GenerateToken");
        BtnIslandCopyToken.Content = Localization.Get("Island_Copy");
        TxtIslandLanFallback.Text = Localization.Get("Island_LanFallback");
        TxtIslandNote.Text = Localization.Get("Island_Note");

        LblLanguage.Text = Localization.Get("General_Language");
        LblTheme.Text = Localization.Get("Appearance_Theme");
        ChkThemeScheduled.Content = Localization.Get("Appearance_ThemeSchedule");
        LblThemeDarkStart.Text = Localization.Get("Appearance_ThemeScheduleDarkStart");
        LblThemeDarkEnd.Text = Localization.Get("Appearance_ThemeScheduleDarkEnd");
        TxtThemeScheduleNote.Text = Localization.Get("Appearance_ThemeScheduleNote");
        LblAccent.Text = Localization.Get("Appearance_Accent");
        LblPosition.Text = Localization.Get("Appearance_Position");
        LblMonitor.Text = Localization.Get("Appearance_Monitor");
        LblMonitorIndex.Text = Localization.Get("Appearance_MonitorIndexLabel");
        LblOffsetX.Text = Localization.Get("Appearance_OffsetX");
        LblOffsetY.Text = Localization.Get("Appearance_OffsetY");
        LblOpacity.Text = Localization.Get("Appearance_Opacity");
        LblIslandSize.Text = Localization.Get("Appearance_IslandSize");
        LblCompactWidth.Text = Localization.Get("Appearance_CompactWidth");
        LblCompactHeight.Text = Localization.Get("Appearance_CompactHeight");
        LblExpandedWidth.Text = Localization.Get("Appearance_ExpandedWidth");
        LblExpandedHeight.Text = Localization.Get("Appearance_ExpandedHeight");
        ChkCompactWidthAuto.Content = Localization.Get("Appearance_Auto");
        ChkCompactHeightAuto.Content = Localization.Get("Appearance_Auto");
        ChkExpandedWidthAuto.Content = Localization.Get("Appearance_Auto");
        ChkExpandedHeightAuto.Content = Localization.Get("Appearance_Auto");
        LblWidgets.Text = Localization.Get("Appearance_Widgets");
        ChkShowWidgets.Content = Localization.Get("Appearance_ShowWidgets");
        LblWeatherCity.Text = Localization.Get("Appearance_WeatherCity");
        ChkWeatherAqi.Content = Localization.Get("Appearance_WeatherAqi");
        ChkWeatherHourly.Content = Localization.Get("Appearance_WeatherHourly");
        ChkWeatherAstro.Content = Localization.Get("Appearance_WeatherAstro");
        TxtWidgetNote.Text = Localization.Get("Appearance_WidgetNote");
        LblLyricsFolder.Text = Localization.Get("Lyrics_Folder");
        LblCiderPort.Text = Localization.Get("Cider_Port");
        LblCiderToken.Text = Localization.Get("Cider_Token");

        ChkStartWithWindows.Content = Localization.Get("General_StartWithWindows");
        ChkHideWhenNoMedia.Content = Localization.Get("General_HideWhenNoMedia");
        ChkFullScreenHide.Content = Localization.Get("General_FullScreenHide");
        ChkLockScreenHide.Content = Localization.Get("General_LockScreenHide");
        ChkShowWhenPaused.Content = Localization.Get("General_ShowWhenPaused");
        ChkAlwaysVisible.Content = Localization.Get("General_AlwaysVisible");
        LblDoubleClick.Text = Localization.Get("General_DoubleClick");
        LblMiddleClick.Text = Localization.Get("General_MiddleClick");
        ChkHoverExpand.Content = Localization.Get("General_HoverExpand");
        LblHoverExpandDelay.Text = Localization.Get("General_HoverExpandDelay");
        LblHoverCollapseDelay.Text = Localization.Get("General_HoverCollapseDelay");
        ChkWheelPage.Content = Localization.Get("General_WheelPage");
        ChkWheelInvert.Content = Localization.Get("General_WheelInvert");
        TxtInteractionHint.Text = Localization.Get("General_InteractionHint");
        CbiDcPlayPause.Content = Localization.Get("DoubleClick_PlayPause");
        CbiDcOpenSettings.Content = Localization.Get("DoubleClick_OpenSettings");
        CbiDcNone.Content = Localization.Get("DoubleClick_None");
        CbiMcPlayPause.Content = Localization.Get("DoubleClick_PlayPause");
        CbiMcOpenSettings.Content = Localization.Get("DoubleClick_OpenSettings");
        CbiMcNone.Content = Localization.Get("DoubleClick_None");
        ChkReduceMotion.Content = Localization.Get("General_ReduceMotion");
        ChkLowPower.Content = Localization.Get("General_LowPower");
        ChkShowLunar.Content = Localization.Get("General_ShowLunar");
        ChkGlobalHotkeys.Content = Localization.Get("General_GlobalHotkeys");
        TxtHotkeysHint.Text = Localization.Get("General_HotkeysHint");
        LblHotkeyToggle.Text = Localization.Get("General_HotkeyToggle");
        LblHotkeyPlayPause.Text = Localization.Get("General_HotkeyPlayPause");
        LblHotkeyNext.Text = Localization.Get("General_HotkeyNext");
        LblHotkeyPrev.Text = Localization.Get("General_HotkeyPrev");
        LblHotkeyExpand.Text = Localization.Get("General_HotkeyExpand");
        LblIntegrationsTitle.Text = Localization.Get("Integrations_Title");
        TxtIntegrationsIntro.Text = Localization.Get("Integrations_Intro");
        ChkWebhook.Content = Localization.Get("Webhook_Enable");
        LblWebhookUrl.Text = Localization.Get("Webhook_UrlLabel");
        LblWebhookSecret.Text = Localization.Get("Webhook_SecretLabel");
        BtnTestWebhook.Content = Localization.Get("Webhook_Test");
        ChkMqtt.Content = Localization.Get("Mqtt_Enable");
        LblMqttBroker.Text = Localization.Get("Mqtt_BrokerLabel");
        LblMqttPort.Text = Localization.Get("Mqtt_PortLabel");
        LblMqttUser.Text = Localization.Get("Mqtt_UserLabel");
        LblMqttPassword.Text = Localization.Get("Mqtt_PasswordLabel");
        LblMqttBaseTopic.Text = Localization.Get("Mqtt_BaseTopicLabel");
        ChkHaDiscovery.Content = Localization.Get("Mqtt_DiscoveryLabel");
        BtnTestMqtt.Content = Localization.Get("Mqtt_Test");
        TxtIntegrationsFoot.Text = Localization.Get("Integrations_Foot");
        LblLowBattery.Text = Localization.Get("General_LowBattery");
        TxtLowBatteryHint.Text = Localization.Get("General_LowBatteryHint");
        ChkLowBatteryPersist.Content = Localization.Get("General_LowBatteryPersist");
        LblCharged.Text = Localization.Get("General_Charged");
        ChkChargedNotify.Content = Localization.Get("General_ChargedCheck");
        LblChargedThreshold.Text = Localization.Get("General_ChargedThreshold");
        TxtChargedHint.Text = Localization.Get("General_ChargedHint");
        ChkUseSystemVolume.Content = Localization.Get("Media_UseSystemVolume");
        LblAudioOutput.Text = Localization.Get("Media_AudioOutput");
        TxtAudioOutputNote.Text = Localization.Get("Media_AudioOutputNote");
        ChkLyricsSourcePick.Content = Localization.Get("Lyrics_SourcePick");
        LblLyricsPreferredSource.Text = Localization.Get("Lyrics_PreferredSource");
        ChkAmllTtml.Content = Localization.Get("Lyrics_AmllToggle");
        ChkOnlineLyrics.Content = Localization.Get("Lyrics_Online");
        ChkStandaloneLyrics.Content = Localization.Get("Lyrics_StandaloneWindow");
        LblLyricsOpacity.Text = Localization.Get("Lyrics_Opacity");
        ChkLyricsLocked.Content = Localization.Get("Lyrics_Locked");
        LblLyricsStyleTitle.Text = Localization.Get("Lyrics_StyleTitle");
        LblLyricsBaseSize.Text = Localization.Get("Lyrics_BaseSize");
        LblLyricsCurrentSize.Text = Localization.Get("Lyrics_CurrentSize");
        LblLyricsLineSpacing.Text = Localization.Get("Lyrics_LineSpacing");
        LblLyricsKaraokeSpeed.Text = Localization.Get("Lyrics_KaraokeSpeed");
        LblLyricsHighlightColor.Text = Localization.Get("Lyrics_HighlightColor");
        LblLyricsBaseColor.Text = Localization.Get("Lyrics_BaseColor");
        TxtLyricsColorNote.Text = Localization.Get("Lyrics_ColorNote");
        ChkBilingual.Content = Localization.Get("MediaInfo_Bilingual");
        ChkCiderEnabled.Content = Localization.Get("Cider_Enabled");
        ChkBluetoothNotify.Content = Localization.Get("Notifications_Bluetooth");
        ChkDeviceNotify.Content = Localization.Get("Notifications_Device");
        ChkCallNotify.Content = Localization.Get("Call_Enabled");
        LblCallApps.Text = Localization.Get("Call_AppsLabel");
        ChkNetworkNotify.Content = Localization.Get("Notifications_Network");
        ChkDiskAlert.Content = Localization.Get("Notifications_Disk");
        LblDiskThreshold.Text = Localization.Get("Disk_Threshold");
        TxtDiskThresholdHint.Text = Localization.Get("Disk_ThresholdHint");
        ChkSingleLine.Content = Localization.Get("Appearance_SingleLine");
        ChkMiniPlayer.Content = Localization.Get("Appearance_MiniPlayer");

        TxtLyricsNote.Text = Localization.Get("Lyrics_CopyrightNote");
        TxtCiderHint.Text = Localization.Get("Cider_HowTo");
        TxtMediaInfo.Text = Localization.Get("Media_SourcePriority");
        LblMediaApps.Text = Localization.Get("Media_Apps");
        TxtMediaNote.Text = Localization.Get("Media_Note");
        TxtAbout.Text = BuildAboutText();


        BtnExport.Content = Localization.Get("Export");
        BtnImport.Content = Localization.Get("Import");
        BtnBrowse.Content = Localization.Get("Browse");
        BtnOpenConfig.Content = Localization.Get("OpenConfigFolder");
        BtnDiagnostics.Content = Localization.Get("Diagnostics");
        if (BtnDiagnosticsBundle is not null) BtnDiagnosticsBundle.Content = Localization.Get("DiagnosticsBundle");


        TabUpdate.Header = Localization.Get("Settings_Update");
        LblKeyCaps.Text = Localization.Get("General_KeyCaps");
        LblThemeTint.Text = Localization.Get("Appearance_ThemeTint");
        TxtThemeTintNote.Text = Localization.Get("Appearance_ThemeTintNote");
        LblAnimationStyle.Text = Localization.Get("Appearance_AnimStyle");
        LblAnimDuration.Text = Localization.Get("Appearance_AnimDuration");
        TxtAnimDurationHint.Text = Localization.Get("Appearance_AnimDurationHint");
        LblFontFamily.Text = Localization.Get("Appearance_FontFamily");
        LblFontScale.Text = Localization.Get("Appearance_FontScale");
        LblCornerRadius.Text = Localization.Get("Appearance_CornerRadius");
        LblThemePackTitle.Text = Localization.Get("ThemePack_Title");
        TxtThemePackNote.Text = Localization.Get("ThemePack_Note");
        BtnExportThemePack.Content = Localization.Get("ThemePack_Export");
        BtnImportThemePack.Content = Localization.Get("ThemePack_Import");
        BtnOpenThemeMarket.Content = Localization.Get("ThemePack_Market");
        ChkCoverTint.Content = Localization.Get("Appearance_CoverTint");
        ChkMarquee.Content = Localization.Get("Appearance_Marquee");
        ChkWallpaperTheme.Content = Localization.Get("Appearance_WallpaperTheme");
        ChkWave.Content = Localization.Get("Wave_Enabled");
        ChkWaveSync.Content = Localization.Get("Wave_Sync");
        ChkNetCurve.Content = Localization.Get("Appearance_NetCurve");
        LblWaveStyle.Text = Localization.Get("Wave_Style");
        LblWaveSensitivity.Text = Localization.Get("Wave_Sensitivity");
        LblWaveHeight.Text = Localization.Get("Wave_Height");
        TxtWaveNote.Text = Localization.Get("Wave_Note");
        LblDndTitle.Text = Localization.Get("Dnd_Title");
        ChkDndManual.Content = Localization.Get("Dnd_Manual");
        ChkDndSchedule.Content = Localization.Get("Dnd_Schedule");
        LblDndStart.Text = Localization.Get("Dnd_Start");
        LblDndEnd.Text = Localization.Get("Dnd_End");
        TxtDndNote.Text = Localization.Get("Dnd_Note");
        LblDndAllowlist.Text = Localization.Get("Dnd_Allowlist");
        UpdateDndStatus();
        LblVolTempTitle.Text = Localization.Get("VolumeTemp_Title");
        ChkVolTemp.Content = Localization.Get("VolumeTemp_Enabled");
        LblVolTempSeconds.Text = Localization.Get("VolumeTemp_Seconds");

        LblUsageMergeTitle.Text = Localization.Get("UsageMerge_Title");
        ChkUsageMerge.Content = Localization.Get("UsageMerge_Enabled");
        LblUsageMergeItems.Text = Localization.Get("UsageMerge_Items");
        ChkUsageMergeMic.Content = Localization.Get("Comp_Mic");
        ChkUsageMergeCam.Content = Localization.Get("Comp_Cam");


        TxtUsageMergeNote.Text = Localization.Get("UsageMerge_Note");
        LblCalendarTitle.Text = Localization.Get("Calendar_Title");
        ChkCalendarEnabled.Content = Localization.Get("Calendar_Enabled");
        LblCalendarPath.Text = Localization.Get("Calendar_Path");
        BtnCalendarPick.Content = Localization.Get("Calendar_Browse");
        LblCalendarAdvance.Text = Localization.Get("Calendar_Advance");
        TxtCalendarNote.Text = Localization.Get("Calendar_Note");
        LblRssTitle.Text = Localization.Get("Rss_Title");
        ChkRssEnabled.Content = Localization.Get("Rss_Enabled");
        LblRssUrls.Text = Localization.Get("Rss_Urls");
        LblRssInterval.Text = Localization.Get("Rss_Interval");
        TxtRssNote.Text = Localization.Get("Rss_Note");
        LblMailTitle.Text = Localization.Get("Mail_Title");
        ChkMailEnabled.Content = Localization.Get("Mail_Enabled");
        LblMailServer.Text = Localization.Get("Mail_Server");
        ChkMailSsl.Content = Localization.Get("Mail_Ssl");
        LblMailUser.Text = Localization.Get("Mail_User");
        LblMailPass.Text = Localization.Get("Mail_Pass");
        LblMailInterval.Text = Localization.Get("Mail_Interval");
        TxtMailNote.Text = Localization.Get("Mail_Note");
        ChkAutoUpdateCheck.Content = Localization.Get("Update_Enabled");
        LblUpdateChannel.Text = Localization.Get("Update_Channel");
        CmbUpdateChannelStable.Content = Localization.Get("Update_ChannelStable");
        CmbUpdateChannelBeta.Content = Localization.Get("Update_ChannelBeta");
        BtnCheckUpdate.Content = Localization.Get("Update_CheckNow");
        BtnRollback.Content = Localization.Get("Update_Rollback");
        BtnRollback.IsEnabled = _updater?.GetRollbackPoint() is not null;
        TxtUpdateNote.Text = Localization.Get("Update_Note");

        _searchIndexDirty = true;
        if (TxtSettingsSearchHint is not null)
            TxtSettingsSearchHint.Text = Localization.Get("Settings_SearchHint");
        RefreshSearchHint(TxtSettingsSearch?.Text);
        if (!string.IsNullOrWhiteSpace(TxtSettingsSearch?.Text))
            RunSettingsSearch(TxtSettingsSearch.Text, openPopup: false);
    }
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updater is null) return;
        BtnCheckUpdate.IsEnabled = false;
        TxtUpdateStatus.Text = string.Empty;
        try
        {
            var found = await _updater.CheckAsync(_vm.Working.UpdateChannel);
            if (found && _updater.LastAvailable is { } info)
            {
                BtnDownloadUpdate.Content = Localization.Get("Update_DownloadInstall");
                BtnDownloadUpdate.Visibility = Visibility.Visible;
                TxtUpdateStatus.Text = string.Format(Localization.Get("Update_AvailableVersion"), info.Version);
                MessageBox.Show(this,
                    string.Format(Localization.Get("Update_AvailableMessage"), info.Version),
                    Localization.Get("Update_Title"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                BtnDownloadUpdate.Visibility = Visibility.Collapsed;
                MessageBox.Show(this, Localization.Get("Update_None"),
                    Localization.Get("Update_Title"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Check update failed: {ex}");
            MessageBox.Show(this, ex.Message, Localization.Get("Update_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
        }
    }

    private async void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updater?.LastAvailable is not { } info) return;
        if (MessageBox.Show(this, string.Format(Localization.Get("Update_ConfirmInstall"), info.Version),
                Localization.Get("Update_Title"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        BtnCheckUpdate.IsEnabled = false;
        BtnDownloadUpdate.IsEnabled = false;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.Value = 0;
        TxtUpdateStatus.Text = Localization.Get("Update_Downloading");
            TxtSignatureStatus.Visibility = Visibility.Collapsed;
        try
        {
            var progress = new Progress<double>(p =>
            {
                UpdateProgress.Value = p;
                TxtUpdateStatus.Text = string.Format(Localization.Get("Update_DownloadingPercent"),
                    (int)Math.Round(p * 100));
            });
            var file = await _updater.DownloadAsync(info, progress);
            UpdateProgress.Value = 1;
            TxtUpdateStatus.Text = Localization.Get("Update_Verified");
            ShowUpdateSignatureStatus();

            // 便携版更新前留一个回滚点；安装包升级由安装器自身管理版本。
            if (!info.Asset.Name.Contains("-Setup-", StringComparison.OrdinalIgnoreCase))
                _updater.CreateRollbackPoint();

            var needsElevation = !UpdaterService.CurrentInstallIsWritable();
            if (!_updater.LaunchInstaller(file, needsElevation))
            {
                MessageBox.Show(this, Localization.Get("Update_LaunchFailed"),
                    Localization.Get("Update_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 给更新脚本一点时间挂起等待，再正常退出；脚本会在进程退出后替换并重启。
            await Task.Delay(400);
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Download update failed", ex);
            MessageBox.Show(this, ex.Message, Localization.Get("Update_Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtUpdateStatus.Text = ex.Message;
            UpdateProgress.Visibility = Visibility.Collapsed;
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
            BtnDownloadUpdate.IsEnabled = true;
        }
    }
    // ── 组件顺序：横向拖拽排序（鼠标捕获 + 落点计算，不经过 OLE DragDrop）──
    // 说明：WPF 的 DragDrop.DoDragDrop 会进入 OLE 嵌套消息循环；在部分注入环境/CLR 组合下
    // 会触发 0xc0000005/0x80131506（本次崩溃即发生在 Chip_PreviewMouseMove → DoDragDrop）。

    /// <summary>把更新包的 Authenticode 校验结果展示出来：已签名显示发布者，未签名明确提示。</summary>
    private void ShowUpdateSignatureStatus()
    {
        if (_updater is null || TxtSignatureStatus is null) return;

        var key = _updater.LastSignatureStatus switch
        {
            SignatureStatus.Trusted => "Update_SignatureTrusted",
            SignatureStatus.NotSigned => "Update_SignatureUnsigned",
            SignatureStatus.Untrusted => "Update_SignatureUntrusted",
            _ => "Update_SignatureUnknown",
        };
        var text = Localization.Get(key);
        if (text.Contains("{0}", StringComparison.Ordinal))
            text = string.Format(text, _updater.LastSignatureSigner);
        TxtSignatureStatus.Text = text;
        TxtSignatureStatus.Visibility = Visibility.Visible;
    }

    private void InitUpdateChannel()
    {
        CmbUpdateChannel.SelectionChanged += (_, _) =>
        {
            var channel = CmbUpdateChannel.SelectedIndex == 1 ? "Beta" : "Stable";
            _vm.Working.UpdateChannel = channel;
        };
        CmbUpdateChannel.SelectedIndex = string.Equals(_vm.Working.UpdateChannel, "Beta", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private void Rollback_Click(object sender, RoutedEventArgs e)
    {
        if (_updater?.GetRollbackPoint() is not { } point)
        {
            MessageBox.Show(this, Localization.Get("Update_RollbackNone"), Localization.Get("Update_Title"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, string.Format(Localization.Get("Update_RollbackConfirm"), point.Version),
                Localization.Get("Update_Title"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var needsElevation = !UpdaterService.CurrentInstallIsWritable();
        if (!_updater.LaunchRollback(needsElevation))
        {
            MessageBox.Show(this, Localization.Get("Update_RollbackFailed"), Localization.Get("Update_Title"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _updater.ClearRollbackPoint();
        MessageBox.Show(this, string.Format(Localization.Get("Update_RollbackStarted"), point.Version),
            Localization.Get("Update_Title"), MessageBoxButton.OK, MessageBoxImage.Information);
        System.Windows.Application.Current.Shutdown();
    }

    private void MediaUp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MediaAppRow row) _vm.MoveMediaApp(row, -1);
    }

    private void MediaDown_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is MediaAppRow row) _vm.MoveMediaApp(row, 1);
    }
    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string color })
        {
            _vm.Working.AccentColor = color;
            AccentBox.Text = color;
        }
    }

    private void BrowseLyrics_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = Localization.Get("Lyrics_Folder"),
            SelectedPath = _vm.Working.LyricsFolder,
            ShowNewFolderButton = true,
        };
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            _vm.Working.LyricsFolder = dlg.SelectedPath;
    }

    private async void ClearLyricsCache_Click(object sender, RoutedEventArgs e)
    {
        if (_island is null) return;
        BtnClearLyricsCache.IsEnabled = false;
        TxtLyricsCacheStatus.Text = "正在清理…";
        try
        {
            await _island.ClearLyricsDiskCacheAsync();
            TxtLyricsCacheStatus.Text = "已清空，正在重新获取当前歌词";
        }
        catch (Exception ex)
        {
            TxtLyricsCacheStatus.Text = "清理失败";
            AppLogger.Warn($"Clear lyrics cache failed: {ex.Message}");
        }
        finally
        {
            BtnClearLyricsCache.IsEnabled = true;
        }
    }
    /// <summary>邮箱密码由 PasswordBox 输入（PasswordBox 不支持绑定），实时写入 Working，随自动保存立即生效。</summary>
    private void MailPass_PasswordChanged(object sender, RoutedEventArgs e)
    {
        _vm.Working.MailPassword = TxtMailPass.Password;
    }

    /// <summary>填充展开卡片模板下拉框（经典/媒体大卡片）。</summary>
    private void InitCardStyle()
    {
        if (CboCardStyle is null) return;
        CboCardStyle.ItemsSource = new[]
        {
            new KeyValuePair<string, string>("Classic", Localization.Get("MediaInfo_CardClassic")),
            new KeyValuePair<string, string>("Hero", Localization.Get("MediaInfo_CardHero")),
        };
        CboCardStyle.DisplayMemberPath = "Value";
        CboCardStyle.SelectedValuePath = "Key";
        CboCardStyle.SelectedValue = _vm.Working.ExpandedCardStyle;
    }

    /// <summary>模板切换即时生效（应用层 Settings.Changed 会刷新展开区块可见性）。</summary>
    private void CardStyle_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CboCardStyle.SelectedValue is string style && style != _vm.Working.ExpandedCardStyle)
            _vm.Working.ExpandedCardStyle = style;
    }

    private void CalendarPick_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "iCalendar 文件 (*.ics)|*.ics|所有文件 (*.*)|*.*", DefaultExt = ".ics" };
        if (dlg.ShowDialog() == true)
            _vm.Working.CalendarIcsPath = dlg.FileName;
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        AppPaths.EnsureDirectories();
        _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{AppPaths.AppDataDir}\"",
            UseShellExecute = true,
        });
    }

    private void MediaCheck_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var theme = new ThemeService();
            theme.Apply(_service.Current);
            var win = new MediaSourceCheckWindow(_service, _cider, theme) { Owner = this };
            win.ShowDialog();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Open media source check failed", ex);
            MessageBox.Show(this, "无法打开媒体源检查：" + ex.Message, "媒体源检查",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Diagnostics_Click(object sender, RoutedEventArgs e)
    {
        string text;
        try
        {
            text = await DiagnosticsCommand.RunAsync(_service, _cider);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Diagnostics failed: {ex}");
            text = "ERROR: " + ex.Message;
        }
        var win = new Window
        {
            Title = Localization.Get("Diagnostics"),
            Width = 640,
            Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new System.Windows.Controls.TextBox
            {
                Text = text,
                IsReadOnly = true,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 12,
                TextWrapping = System.Windows.TextWrapping.Wrap,
                VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
                Margin = new Thickness(8),
            },
        };
        win.ShowDialog();
    }

    /// <summary>导出诊断包：日志 + 崩溃转储 + 脱敏设置，方便用户一键反馈。</summary>
    private async void ExportDiagnosticsBundle_Click(object sender, RoutedEventArgs e)
    {
        BtnDiagnosticsBundle.IsEnabled = false;
        try
        {
            string extra;
            try { extra = await DiagnosticsCommand.RunAsync(_service, _cider); }
            catch (Exception ex) { extra = "diagnostics unavailable: " + ex.Message; }

            var path = await Task.Run(() => DiagnosticsBundleService.CreateBundle(extraReport: extra));
            MessageBox.Show(this, string.Format(Localization.Get("DiagnosticsBundleDone"), path),
                Localization.Get("DiagnosticsBundle"), MessageBoxButton.OK, MessageBoxImage.Information);

            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            catch { /* 打不开资源管理器时忽略 */ }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Create diagnostics bundle failed", ex);
            MessageBox.Show(this, string.Format(Localization.Get("DiagnosticsBundleFailed"), ex.Message),
                Localization.Get("DiagnosticsBundle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BtnDiagnosticsBundle.IsEnabled = true;
        }
    }
    /// <summary>导出只包含外观字段的主题包，不含账号、令牌或文件路径。</summary>
    private async void ExportThemePack_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            FileName = "winislands-theme.json",
            Filter = Localization.Get("ThemePack_Filter"),
            DefaultExt = ".json",
        };
        if (dlg.ShowDialog(this) != true) return;

        BtnExportThemePack.IsEnabled = false;
        try
        {
            await ThemePackService.WriteFileAsync(dlg.FileName, _vm.Working).ConfigureAwait(true);
            TxtThemePackStatus.Text = Localization.Get("ThemePack_Exported");
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Export theme pack failed: {ex.Message}");
            MessageBox.Show(this, ex.Message, Localization.Get("Settings"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            BtnExportThemePack.IsEnabled = true;
        }
    }

    private async void ImportThemePack_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = Localization.Get("ThemePack_Filter"),
            DefaultExt = ".json",
        };
        if (dlg.ShowDialog(this) != true) return;

        BtnImportThemePack.IsEnabled = false;
        ThemePackAnalysis analysis;
        try
        {
            analysis = await ThemePackService.ReadFileAsync(dlg.FileName).ConfigureAwait(true);
        }
        finally
        {
            BtnImportThemePack.IsEnabled = true;
        }
        if (!analysis.Success)
        {
            var message = analysis.Status switch
            {
                ThemePackStatus.TooLarge => Localization.Get("ThemePack_TooLarge"),
                ThemePackStatus.UnsupportedVersion => Localization.Get("ThemePack_UnsupportedVersion"),
                ThemePackStatus.UnsafeValue => string.Format(
                    Localization.Get("ThemePack_Unsafe"), analysis.Error ?? string.Empty),
                ThemePackStatus.FileError => Localization.Get("ThemePack_FileError"),
                _ => Localization.Get("ThemePack_Invalid"),
            };
            TxtThemePackStatus.Text = Localization.Get("ThemePack_Failed");
            MessageBox.Show(this, message, Localization.Get("ThemePack_Import"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var pack = analysis.Pack!;
        var name = string.IsNullOrWhiteSpace(pack.Name)
            ? Localization.Get("ThemePack_Unnamed")
            : pack.Name;
        if (MessageBox.Show(this, string.Format(Localization.Get("ThemePack_Confirm"), name),
                Localization.Get("ThemePack_Import"), MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        ApplyThemePack(pack);
        TxtThemePackStatus.Text = string.Format(Localization.Get("ThemePack_Imported"), name);
    }

    /// <summary>主题市场：与本地导入共用同一条应用/落盘/刷新链路。</summary>
    private void OpenThemeMarket_Click(object sender, RoutedEventArgs e)
    {
        var win = new ThemeMarketWindow(_service, ApplyThemePack) { Owner = this };
        win.ShowDialog();
    }

    private void ApplyThemePack(ThemePack pack)
    {
        ThemePackService.Apply(_vm.Working, pack);
        _vm.Save();
        _lastAppliedJson = SettingsService.Serialize(_vm.Working);
        RefreshAppearanceBindings();
        TxtThemePackStatus.Text = string.Format(Localization.Get("ThemePack_Imported"),
            string.IsNullOrWhiteSpace(pack.Name) ? Localization.Get("ThemePack_Unnamed") : pack.Name);
    }

    /// <summary>主题包导入后，让非可观察的设置对象重新绑定到外观页控件。</summary>
    private void RefreshAppearanceBindings()
    {
        _sizeSlidersInitialized = false;
        var dc = DataContext;
        DataContext = null;
        DataContext = dc;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _sizeSlidersInitialized = true;
            FixInheritedBlackText();
        }));
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsImportService.HasSensitiveValues(_service.Current)
            && MessageBox.Show(this, Localization.Get("Settings_ExportSensitive"), Localization.Get("Export"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        var dlg = new SaveFileDialog
        {
            FileName = "winisland-settings.json",
            Filter = "JSON|*.json",
            DefaultExt = ".json",
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            await File.WriteAllTextAsync(dlg.FileName, _service.Export());
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Export settings failed: {ex.Message}");
            MessageBox.Show(this, ex.Message, Localization.Get("Settings"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "JSON|*.json", DefaultExt = ".json" };
        if (dlg.ShowDialog(this) != true) return;

        var analysis = await SettingsImportService.ReadFileAsync(dlg.FileName);
        if (!analysis.Success)
        {
            ShowImportError(analysis);
            return;
        }

        var confirm = string.Format(Localization.Get("Settings_ImportConfirm"),
            analysis.SourceVersion, AppSettings.CurrentVersion);
        if (analysis.Migrated)
            confirm += "\n\n" + Localization.Get("Settings_ImportMigrated");
        if (analysis.ContainsSensitiveValues)
            confirm += "\n\n" + Localization.Get("Settings_ImportSensitive");

        if (MessageBox.Show(this, confirm, Localization.Get("Import"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        if (!_service.TryImport(analysis, out var backupPath))
        {
            MessageBox.Show(this, Localization.Get("ImportFailed"), Localization.Get("Settings"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var success = backupPath is null
            ? Localization.Get("SettingsSaved")
            : string.Format(Localization.Get("Settings_ImportSuccessBackup"), backupPath);
        MessageBox.Show(this, success, Localization.Get("Settings"), MessageBoxButton.OK, MessageBoxImage.Information);
        Close();
    }

    private void ShowImportError(SettingsImportAnalysis analysis)
    {
        var message = analysis.Status switch
        {
            SettingsImportStatus.TooLarge => Localization.Get("Settings_ImportTooLarge"),
            SettingsImportStatus.UnsupportedVersion => string.Format(
                Localization.Get("Settings_ImportFutureVersion"), analysis.SourceVersion, AppSettings.CurrentVersion),
            SettingsImportStatus.FileError => Localization.Get("Settings_ImportFileError"),
            _ => Localization.Get("Settings_ImportInvalid"),
        };
        MessageBox.Show(this, message, Localization.Get("Settings"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>快捷操作设置行：上移/下移（Tag 为方向）。</summary>
    private void QuickActionMove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.ButtonBase btn
            && btn.Tag is string dir && btn.CommandParameter is string key)
            _vm.MoveQuickAction(key, dir == "1" ? 1 : -1);
    }

    /// <summary>关于页：在 WinIslands 名称后追加当前版本号（如 WinIslands 1.1.7）。</summary>
    private static string BuildAboutText()
    {
        var about = Localization.Get("About_Text");
        try
        {
            var ver = typeof(SettingsWindow).Assembly.GetName().Version;
            if (ver is null) return about;
            const string name = "WinIslands";
            var idx = about.IndexOf(name, StringComparison.Ordinal);
            if (idx < 0) return about;
            return about.Insert(idx + name.Length, string.Concat(" ", ver.ToString(3)));
        }
        catch
        {
            return about;
        }
    }

}

    /// <summary>唤起来源应用窗口所需的少量 Win32 互操作。</summary>
internal static class NativeUser32
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);
}
