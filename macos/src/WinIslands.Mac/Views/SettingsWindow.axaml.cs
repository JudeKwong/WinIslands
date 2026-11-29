using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using WinIslands.Mac.Services;
using WinIslands.Mac.UI;
using WinIslands.Services;

namespace WinIslands.Mac.Views;

/// <summary>
/// macOS 风格设置窗口：左侧列表导航 + 右侧内容；全部改动即时生效并落盘，无“确定/完成”按钮。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly IslandApiServer? _api;
    private readonly NotificationHistoryService? _history;
    private readonly IntegrationsService? _integrations;
    private readonly PluginService? _plugins;
    private readonly UpdaterService _updater = new();
    private bool _loading;
    private bool _reallyClosing;

    private ListBox? _nav;
    private StackPanel? _pageGeneral, _pageMedia, _pageApi, _pageLyrics, _pageNotify, _pageWidgets, _pagePlugins, _pageHotkeys, _pageAbout;
    private ComboBox? _langBox, _themeBox, _posBox, _animBox, _doubleClickBox, _lyricsSourceBox;
    private ComboBox? _monitorBox;
    private ComboBox? _themePresetBox;
    private TextBox? _accentColorBox;
    private Slider? _cornerRadiusSlider;
    private TextBlock? _cornerRadiusLabel;
    private Button? _themeMarketButton;
    private ThemeMarketWindow? _themeMarketWindow;
    private TextBox? _monitorIndexBox;
    private CheckBox? _lowPowerBox;
    private TextBox? _artworkCacheLimitBox;
    private CheckBox? _macNotifyBox;
    private Button? _exportSettingsButton, _importSettingsButton;
    private TextBlock? _importStatusText;
    private CheckBox? _dndEnabledBox, _dndManualBox;
    private TextBox? _dndStartHourBox, _dndStartMinuteBox, _dndEndHourBox, _dndEndMinuteBox;
    private TextBox? _weatherCityBox;
    private CheckBox? _weatherIdleBox, _weatherPlayingBox, _weatherHourlyBox, _weatherAirQualityBox, _weatherSunTimesBox;
    private CheckBox? _cpuIdleBox, _cpuPlayingBox, _ramIdleBox, _ramPlayingBox;
    private CheckBox? _gpuIdleBox, _gpuPlayingBox, _netIdleBox, _netPlayingBox;
    private CheckBox? _diskIdleBox, _diskPlayingBox, _batteryIdleBox, _batteryPlayingBox;
    private CheckBox? _hotkeysEnabledBox, _quickLauncherEnabledBox;
    private CheckBox? _autoLowPowerBox;
    private CheckBox? _autoRestartOnHangBox;
    private CheckBox? _reduceMotionBox;
    private CheckBox? _launcherCalculatorBox, _launcherUnitConvertBox, _launcherClipboardBox, _launcherWindowSwitchBox;
    private TextBox? _hotkeyToggleBox, _hotkeyPlayPauseBox, _hotkeyNextBox, _hotkeyPrevBox, _hotkeyExpandBox, _hotkeyLauncherBox;
    private Slider? _animDurSlider;
    private TextBlock? _animDurLabel;
    private CheckBox? _hideNoMediaBox, _alwaysVisibleBox, _hoverExpandBox;
    private TextBox? _hoverExpandDelayBox, _hoverCollapseDelayBox;
    private CheckBox? _ciderEnabledBox;
    private TextBox? _ciderPortBox, _ciderTokenBox;
    private CheckBox? _apiEnabledBox;
    private TextBox? _apiPortBox, _apiTokenBox, _apiDurationBox;
    private TextBlock? _apiStatusText;
    private CheckBox? _apiLanBox, _webhookEnabledBox, _mqttEnabledBox, _haDiscoveryBox;
    private TextBox? _apiLanTokenBox, _webhookUrlBox, _webhookSecretBox;
    private TextBox? _mqttHostBox, _mqttPortBox, _mqttUserBox, _mqttPasswordBox, _mqttBaseTopicBox;
    private Button? _buttonApiLanToken, _buttonPairCode, _buttonRemoveDevice, _buttonTestWebhook, _buttonTestMqtt;
    private TextBlock? _pairCodeText, _pairStatusText, _webhookStatusText, _mqttStatusText;
    private ListBox? _pairedDevicesList;
    private DispatcherTimer? _integrationTimer;
    private bool _integrationTestRunning;
    private string _deviceSignature = "";

    private sealed class IslandDeviceRow
    {
        public string Name { get; init; } = "";
        public string Detail { get; init; } = "";
        public IslandPairedDevice? Device { get; init; }
    }
    private CheckBox? _amllBox, _onlineLyricsBox;
    private TextBox? _lyricsFolderBox;
    private TextBlock? _aboutVersion;
    private ListBox? _historyList;
    private TextBlock? _historyEmptyText, _historyCountText;
    private ListBox? _pluginsList;
    private TextBlock? _pluginsEmptyText, _pluginStatusText;
    private Button? _pluginToggleButton, _pluginRestartButton, _pluginExportButton,
        _pluginImportButton, _pluginReloadButton, _pluginOpenFolderButton, _pluginMarketButton;
    private PluginMarketWindow? _pluginMarketWindow;
    private CheckBox? _autoUpdateBox;
    private Button? _checkUpdateButton, _openReleasesButton, _downloadUpdateButton;
    private TextBlock? _updateStatusText;

    /// <summary>用户点击“打开逐字歌词编辑器…”，由 App 负责创建/激活单例窗口。</summary>
    public event EventHandler? OpenLyricsEditorRequested;

    public SettingsWindow(SettingsService settings, IslandApiServer? api,
        IntegrationsService? integrations = null, NotificationHistoryService? history = null,
        PluginService? plugins = null)
    {
        _settings = settings;
        _api = api;
        _integrations = integrations;
        _history = history;
        _plugins = plugins;
        InitializeComponent();

        // 屏幕阅读器名称（模板内元素在加载完成后再补一次）。
        Accessibility.Apply(this);
        UiText.SetLanguage(_settings.Current.Language);
        UiText.Apply(this);
        Loaded += (_, _) =>
        {
            Accessibility.Apply(this);
            UiText.Apply(this);
            RefreshLocalizedLabels();
        };

        _nav = this.FindControl<ListBox>("NavList");
        _pageGeneral = this.FindControl<StackPanel>("PageGeneral");
        _pageMedia = this.FindControl<StackPanel>("PageMedia");
        _pageApi = this.FindControl<StackPanel>("PageApi");
        _pageLyrics = this.FindControl<StackPanel>("PageLyrics");
        _pageNotify = this.FindControl<StackPanel>("PageNotify");
        _pageWidgets = this.FindControl<StackPanel>("PageWidgets");
        _pageHotkeys = this.FindControl<StackPanel>("PageHotkeys");
        _pageAbout = this.FindControl<StackPanel>("PageAbout");
        _langBox = this.FindControl<ComboBox>("LangBox");
        _themeBox = this.FindControl<ComboBox>("ThemeBox");
        _themePresetBox = this.FindControl<ComboBox>("ThemePresetBox");
        _accentColorBox = this.FindControl<TextBox>("AccentColorBox");
        _cornerRadiusSlider = this.FindControl<Slider>("CornerRadiusSlider");
        _cornerRadiusLabel = this.FindControl<TextBlock>("CornerRadiusLabel");
        _themeMarketButton = this.FindControl<Button>("ThemeMarketButton");
        if (_themePresetBox is not null) _themePresetBox.ItemsSource = ThemePresetLabels;
        _posBox = this.FindControl<ComboBox>("PosBox");
        _monitorBox = this.FindControl<ComboBox>("MonitorBox");
        _monitorIndexBox = this.FindControl<TextBox>("MonitorIndexBox");
        _lowPowerBox = this.FindControl<CheckBox>("LowPowerBox");
        _artworkCacheLimitBox = this.FindControl<TextBox>("ArtworkCacheLimitBox");
        _macNotifyBox = this.FindControl<CheckBox>("MacNotifyBox");
        _exportSettingsButton = this.FindControl<Button>("ExportSettingsButton");
        _importSettingsButton = this.FindControl<Button>("ImportSettingsButton");
        _importStatusText = this.FindControl<TextBlock>("ImportStatusText");
        _dndEnabledBox = this.FindControl<CheckBox>("DndEnabledBox");
        _dndManualBox = this.FindControl<CheckBox>("DndManualBox");
        _dndStartHourBox = this.FindControl<TextBox>("DndStartHourBox");
        _dndStartMinuteBox = this.FindControl<TextBox>("DndStartMinuteBox");
        _dndEndHourBox = this.FindControl<TextBox>("DndEndHourBox");
        _dndEndMinuteBox = this.FindControl<TextBox>("DndEndMinuteBox");
        _weatherCityBox = this.FindControl<TextBox>("WeatherCityBox");
        _weatherIdleBox = this.FindControl<CheckBox>("WeatherIdleBox");
        _weatherPlayingBox = this.FindControl<CheckBox>("WeatherPlayingBox");
        _weatherHourlyBox = this.FindControl<CheckBox>("WeatherHourlyBox");
        _weatherAirQualityBox = this.FindControl<CheckBox>("WeatherAirQualityBox");
        _weatherSunTimesBox = this.FindControl<CheckBox>("WeatherSunTimesBox");
        _cpuIdleBox = this.FindControl<CheckBox>("CpuIdleBox");
        _cpuPlayingBox = this.FindControl<CheckBox>("CpuPlayingBox");
        _ramIdleBox = this.FindControl<CheckBox>("RamIdleBox");
        _ramPlayingBox = this.FindControl<CheckBox>("RamPlayingBox");
        _gpuIdleBox = this.FindControl<CheckBox>("GpuIdleBox");
        _gpuPlayingBox = this.FindControl<CheckBox>("GpuPlayingBox");
        _netIdleBox = this.FindControl<CheckBox>("NetIdleBox");
        _netPlayingBox = this.FindControl<CheckBox>("NetPlayingBox");
        _diskIdleBox = this.FindControl<CheckBox>("DiskIdleBox");
        _diskPlayingBox = this.FindControl<CheckBox>("DiskPlayingBox");
        _batteryIdleBox = this.FindControl<CheckBox>("BatteryIdleBox");
        _batteryPlayingBox = this.FindControl<CheckBox>("BatteryPlayingBox");
        _hotkeysEnabledBox = this.FindControl<CheckBox>("HotkeysEnabledBox");
        _hotkeyToggleBox = this.FindControl<TextBox>("HotkeyToggleBox");
        _hotkeyPlayPauseBox = this.FindControl<TextBox>("HotkeyPlayPauseBox");
        _hotkeyNextBox = this.FindControl<TextBox>("HotkeyNextBox");
        _hotkeyPrevBox = this.FindControl<TextBox>("HotkeyPrevBox");
        _hotkeyExpandBox = this.FindControl<TextBox>("HotkeyExpandBox");
        _hotkeyLauncherBox = this.FindControl<TextBox>("HotkeyLauncherBox");
        _quickLauncherEnabledBox = this.FindControl<CheckBox>("QuickLauncherEnabledBox");
        _autoLowPowerBox = this.FindControl<CheckBox>("AutoLowPowerBox");
        _autoRestartOnHangBox = this.FindControl<CheckBox>("AutoRestartOnHangBox");
        _reduceMotionBox = this.FindControl<CheckBox>("ReduceMotionBox");
        _launcherCalculatorBox = this.FindControl<CheckBox>("LauncherCalculatorBox");
        _launcherUnitConvertBox = this.FindControl<CheckBox>("LauncherUnitConvertBox");
        _launcherClipboardBox = this.FindControl<CheckBox>("LauncherClipboardBox");
        _launcherWindowSwitchBox = this.FindControl<CheckBox>("LauncherWindowSwitchBox");
        _animBox = this.FindControl<ComboBox>("AnimBox");
        _doubleClickBox = this.FindControl<ComboBox>("DoubleClickBox");
        _animDurSlider = this.FindControl<Slider>("AnimDurSlider");
        _animDurLabel = this.FindControl<TextBlock>("AnimDurLabel");
        _hideNoMediaBox = this.FindControl<CheckBox>("HideNoMediaBox");
        _alwaysVisibleBox = this.FindControl<CheckBox>("AlwaysVisibleBox");
        _hoverExpandBox = this.FindControl<CheckBox>("HoverExpandBox");
        _hoverExpandDelayBox = this.FindControl<TextBox>("HoverExpandDelayBox");
        _hoverCollapseDelayBox = this.FindControl<TextBox>("HoverCollapseDelayBox");
        _ciderEnabledBox = this.FindControl<CheckBox>("CiderEnabledBox");
        _ciderPortBox = this.FindControl<TextBox>("CiderPortBox");
        _ciderTokenBox = this.FindControl<TextBox>("CiderTokenBox");
        _apiEnabledBox = this.FindControl<CheckBox>("ApiEnabledBox");
        _apiPortBox = this.FindControl<TextBox>("ApiPortBox");
        _apiTokenBox = this.FindControl<TextBox>("ApiTokenBox");
        _apiDurationBox = this.FindControl<TextBox>("ApiDurationBox");
        _apiStatusText = this.FindControl<TextBlock>("ApiStatusText");
        _apiLanBox = this.FindControl<CheckBox>("ApiLanBox");
        _apiLanTokenBox = this.FindControl<TextBox>("ApiLanTokenBox");
        _buttonApiLanToken = this.FindControl<Button>("ButtonApiLanToken");
        _buttonPairCode = this.FindControl<Button>("ButtonPairCode");
        _pairCodeText = this.FindControl<TextBlock>("PairCodeText");
        _pairStatusText = this.FindControl<TextBlock>("PairStatusText");
        _pairedDevicesList = this.FindControl<ListBox>("PairedDevicesList");
        _buttonRemoveDevice = this.FindControl<Button>("ButtonRemoveDevice");
        _webhookEnabledBox = this.FindControl<CheckBox>("WebhookEnabledBox");
        _webhookUrlBox = this.FindControl<TextBox>("WebhookUrlBox");
        _webhookSecretBox = this.FindControl<TextBox>("WebhookSecretBox");
        _buttonTestWebhook = this.FindControl<Button>("ButtonTestWebhook");
        _webhookStatusText = this.FindControl<TextBlock>("WebhookStatusText");
        _mqttEnabledBox = this.FindControl<CheckBox>("MqttEnabledBox");
        _mqttHostBox = this.FindControl<TextBox>("MqttHostBox");
        _mqttPortBox = this.FindControl<TextBox>("MqttPortBox");
        _mqttUserBox = this.FindControl<TextBox>("MqttUserBox");
        _mqttPasswordBox = this.FindControl<TextBox>("MqttPasswordBox");
        _mqttBaseTopicBox = this.FindControl<TextBox>("MqttBaseTopicBox");
        _haDiscoveryBox = this.FindControl<CheckBox>("HaDiscoveryBox");
        _buttonTestMqtt = this.FindControl<Button>("ButtonTestMqtt");
        _mqttStatusText = this.FindControl<TextBlock>("MqttStatusText");
        _lyricsSourceBox = this.FindControl<ComboBox>("LyricsSourceBox");
        _amllBox = this.FindControl<CheckBox>("AmllBox");
        _onlineLyricsBox = this.FindControl<CheckBox>("OnlineLyricsBox");
        _lyricsFolderBox = this.FindControl<TextBox>("LyricsFolderBox");
        _aboutVersion = this.FindControl<TextBlock>("AboutVersion");
        _historyList = this.FindControl<ListBox>("HistoryList");
        _historyEmptyText = this.FindControl<TextBlock>("HistoryEmptyText");
        _historyCountText = this.FindControl<TextBlock>("HistoryCountText");
        _pagePlugins = this.FindControl<StackPanel>("PagePlugins");
        _pluginsList = this.FindControl<ListBox>("PluginsList");
        _pluginsEmptyText = this.FindControl<TextBlock>("PluginsEmptyText");
        _pluginStatusText = this.FindControl<TextBlock>("PluginStatusText");
        _pluginToggleButton = this.FindControl<Button>("PluginToggleButton");
        _pluginRestartButton = this.FindControl<Button>("PluginRestartButton");
        _pluginExportButton = this.FindControl<Button>("PluginExportButton");
        _pluginImportButton = this.FindControl<Button>("PluginImportButton");
        _pluginReloadButton = this.FindControl<Button>("PluginReloadButton");
        _pluginOpenFolderButton = this.FindControl<Button>("PluginOpenFolderButton");
        _pluginMarketButton = this.FindControl<Button>("PluginMarketButton");
        _autoUpdateBox = this.FindControl<CheckBox>("AutoUpdateBox");
        _checkUpdateButton = this.FindControl<Button>("CheckUpdateButton");
        _openReleasesButton = this.FindControl<Button>("OpenReleasesButton");
        _downloadUpdateButton = this.FindControl<Button>("DownloadUpdateButton");
        _updateStatusText = this.FindControl<TextBlock>("UpdateStatusText");
        var openLyricsButton = this.FindControl<Button>("OpenLyricsEditorButton");
        if (openLyricsButton is not null)
            openLyricsButton.Click += (_, _) => OpenLyricsEditorRequested?.Invoke(this, EventArgs.Empty);

        if (_nav is not null) _nav.SelectionChanged += (_, _) => SwitchPage(_nav.SelectedIndex);
        SetupHistory();
        WireEvents();
        LoadFromSettings();
        SetupIntegrationPanel();
        SetupPluginsPanel();

        _aboutVersion!.Text = UiText.F("WinIslands {0}（macOS）", typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "2.0.2");
        Closing += (_, e) =>
        {
            if (_reallyClosing) return;
            e.Cancel = true; // 关闭即隐藏，复用同一窗口
            Hide();
        };
    }

    /// <summary>供托盘/入口直接跳到指定设置页。</summary>
    public void SelectPage(int index)
    {
        if (_nav is null) return;
        if (index < 0 || index >= _nav.ItemCount) return;
        _nav.SelectedIndex = index;
    }

    private void SetupHistory()
    {
        if (_history is null) return;
        if (_historyList is not null) _historyList.ItemsSource = _history.Items;
        if (this.FindControl<Button>("HistoryMarkReadButton") is { } markRead)
            markRead.Click += (_, _) => _history.MarkAllRead();
        if (this.FindControl<Button>("HistoryClearButton") is { } clear)
            clear.Click += (_, _) => _history.Clear();
        _history.Items.CollectionChanged += (_, _) => UpdateHistoryState();
        UpdateHistoryState();
    }

    private void UpdateHistoryState()
    {
        var count = _history?.Items.Count ?? 0;
        if (_historyEmptyText is not null) _historyEmptyText.IsVisible = count == 0;
        if (_historyCountText is not null) _historyCountText.Text = count == 0 ? "" : UiText.F("共 {0} 条", count);
    }

    /// <summary>真正退出前调用（绕过“关闭即隐藏”逻辑）。</summary>
    public void CloseForQuit()
    {
        _integrationTimer?.Stop();
        _pluginMarketWindow?.Close();
        _pluginMarketWindow = null;
        _reallyClosing = true;
        Close();
    }

    // 与 Avalonia.NameGenerator 生成代码等价（生成器需 Roslyn 4.14+，本机 SDK 为 4.11）
    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void SwitchPage(int index)
    {
        if (_pageGeneral is null) return;
        _pageGeneral.IsVisible = index == 0;
        _pageMedia!.IsVisible = index == 1;
        _pageApi!.IsVisible = index == 2;
        _pageLyrics!.IsVisible = index == 3;
        _pageNotify!.IsVisible = index == 4;
        _pageWidgets!.IsVisible = index == 5;
        _pagePlugins!.IsVisible = index == 6;
        _pageHotkeys!.IsVisible = index == 7;
        _pageAbout!.IsVisible = index == 8;
    }

    private void WireEvents()
    {
        if (_langBox is not null)
            _langBox.SelectionChanged += (_, _) =>
{
    Apply(() => _settings.Current.Language = _langBox.SelectedIndex == 1 ? "en-US" : "zh-CN");
    UiText.SetLanguage(_settings.Current.Language);
    UiText.Apply(this);
    RefreshLocalizedLabels();
    RefreshApiStatus();
    UpdateIntegrationHealth();
};
        if (_themeBox is not null)
            _themeBox.SelectionChanged += (_, _) => Apply(() =>
            {
                _settings.Current.Theme = _themeBox.SelectedIndex switch
                {
                    1 => ThemeMode.Light,
                    2 => ThemeMode.Dark,
                    _ => ThemeMode.Auto,
                };
                ApplyThemeVariant(_settings.Current.Theme);
            });
        if (_themePresetBox is not null)
            _themePresetBox.SelectionChanged += (_, _) =>
            {
                var index = _themePresetBox.SelectedIndex;
                if (index < 0 || index >= ThemePresetKeys.Length) return;
                Apply(() => _settings.Current.ThemePreset = ThemePresetKeys[index]);
            };
        BindTextBox(_accentColorBox, value =>
        {
            var hex = NormalizeHexColor(value);
            if (hex is not null) _settings.Current.AccentColor = hex;
        });
        if (_cornerRadiusSlider is not null)
            _cornerRadiusSlider.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty || _loading) return;
                var radius = Math.Clamp((int)_cornerRadiusSlider.Value, 16, 40);
                if (_cornerRadiusLabel is not null) _cornerRadiusLabel.Text = UiText.F("岛体圆角：{0}", radius);
                Apply(() => _settings.Current.CornerRadius = radius);
            };
        if (_themeMarketButton is not null)
            _themeMarketButton.Click += (_, _) => OpenThemeMarket();
        if (_posBox is not null)
            _posBox.SelectionChanged += (_, _) => Apply(() => _settings.Current.Position = _posBox.SelectedIndex == 1 ? IslandPosition.Right : IslandPosition.Center);
        if (_animBox is not null)
            _animBox.SelectionChanged += (_, _) => Apply(() => _settings.Current.AnimationStyle = _animBox.SelectedIndex switch
            {
                1 => "Soft",
                2 => "Elastic",
                3 => "Fade",
                _ => "Spring",
            });
        if (_animDurSlider is not null)
            _animDurSlider.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty) return;
                if (_loading) return;
                var v = (int)_animDurSlider.Value;
                if (_animDurLabel is not null) _animDurLabel.Text = UiText.F("动画时长：{0}ms", v);
                Apply(() => _settings.Current.IslandAnimationDuration = v);
            };
        if (_doubleClickBox is not null)
            _doubleClickBox.SelectionChanged += (_, _) => Apply(() => _settings.Current.DoubleClickAction = _doubleClickBox.SelectedIndex switch
            {
                1 => "OpenSettings",
                2 => "None",
                _ => "PlayPause",
            });
        if (_hideNoMediaBox is not null)
            _hideNoMediaBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.HideWhenNoMedia = _hideNoMediaBox.IsChecked == true);
        if (_alwaysVisibleBox is not null)
            _alwaysVisibleBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.IslandAlwaysVisible = _alwaysVisibleBox.IsChecked == true);
        if (_hoverExpandBox is not null)
            _hoverExpandBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.HoverExpandEnabled = _hoverExpandBox.IsChecked == true);
        BindIntBox(_hoverExpandDelayBox, v => _settings.Current.HoverExpandDelayMs = Math.Clamp(v, 0, 1500));
        BindIntBox(_hoverCollapseDelayBox, v => _settings.Current.HoverCollapseDelayMs = Math.Clamp(v, 0, 2000));

        if (_ciderEnabledBox is not null)
            _ciderEnabledBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.CiderEnabled = _ciderEnabledBox.IsChecked == true);
        BindIntBox(_ciderPortBox, v => _settings.Current.CiderPort = v);
        BindTextBox(_ciderTokenBox, v => _settings.Current.CiderToken = v);

        if (_apiEnabledBox is not null)
            _apiEnabledBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.IslandApiEnabled = _apiEnabledBox.IsChecked == true);
        BindIntBox(_apiPortBox, v =>
        {
            if (v is > 0 and < 65536) _settings.Current.IslandApiPort = v;
        });
        BindTextBox(_apiTokenBox, v => _settings.Current.IslandApiToken = v);
        BindIntBox(_apiDurationBox, v =>
        {
            if (v > 0) _settings.Current.IslandApiDefaultDuration = v;
        });
        if (_apiPortBox is not null)
            _apiPortBox.LostFocus += (_, _) => RestartApiIfNeeded();

        if (_apiLanBox is not null)
            _apiLanBox.IsCheckedChanged += (_, _) =>
            {
                Apply(() => _settings.Current.IslandApiAllowLan = _apiLanBox.IsChecked == true);
                UpdateLanControls();
            };
        BindTextBox(_apiLanTokenBox, v => _settings.Current.IslandApiLanToken = v.Trim());
        if (_buttonApiLanToken is not null)
            _buttonApiLanToken.Click += (_, _) => Apply(() =>
                _settings.Current.IslandApiLanToken = IslandApiServer.GenerateToken());
        if (_buttonPairCode is not null)
            _buttonPairCode.Click += (_, _) => GeneratePairCode();
        if (_buttonRemoveDevice is not null)
            _buttonRemoveDevice.Click += (_, _) => RemoveSelectedDevice();

        if (_webhookEnabledBox is not null)
            _webhookEnabledBox.IsCheckedChanged += (_, _) =>
                Apply(() => _settings.Current.WebhookEnabled = _webhookEnabledBox.IsChecked == true);
        BindTextBox(_webhookUrlBox, v => _settings.Current.WebhookUrl = v.Trim());
        BindTextBox(_webhookSecretBox, v => _settings.Current.WebhookSecret = v);
        if (_buttonTestWebhook is not null)
            _buttonTestWebhook.Click += async (_, _) => await TestWebhookAsync();

        if (_mqttEnabledBox is not null)
            _mqttEnabledBox.IsCheckedChanged += (_, _) =>
                Apply(() => _settings.Current.MqttEnabled = _mqttEnabledBox.IsChecked == true);
        BindTextBox(_mqttHostBox, v => _settings.Current.MqttHost = v.Trim());
        BindIntBox(_mqttPortBox, v =>
        {
            if (v is > 0 and < 65536) _settings.Current.MqttPort = v;
        });
        BindTextBox(_mqttUserBox, v => _settings.Current.MqttUser = v);
        BindTextBox(_mqttPasswordBox, v => _settings.Current.MqttPassword = v);
        BindTextBox(_mqttBaseTopicBox, v =>
            _settings.Current.MqttBaseTopic = string.IsNullOrWhiteSpace(v) ? "winislands" : v.Trim());
        if (_haDiscoveryBox is not null)
            _haDiscoveryBox.IsCheckedChanged += (_, _) =>
                Apply(() => _settings.Current.HomeAssistantDiscoveryEnabled = _haDiscoveryBox.IsChecked == true);
        if (_buttonTestMqtt is not null)
            _buttonTestMqtt.Click += async (_, _) => await TestMqttAsync();

        if (_monitorBox is not null)
            _monitorBox.SelectionChanged += (_, _) => Apply(() => _settings.Current.Monitor = _monitorBox.SelectedIndex switch
            {
                1 => MonitorSelection.All,
                2 => MonitorSelection.Index,
                _ => MonitorSelection.Primary,
            });
        BindIntBox(_monitorIndexBox, v => _settings.Current.MonitorIndex = Math.Clamp(v, 0, 15));
        if (_lowPowerBox is not null)
            _lowPowerBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.LowPowerMode = _lowPowerBox.IsChecked == true);
        BindCheckBox(_autoLowPowerBox, v => _settings.Current.AutoLowPowerOnBattery = v);
        BindCheckBox(_reduceMotionBox, v => _settings.Current.ReduceMotion = v);
        BindIntBox(_artworkCacheLimitBox, v => _settings.Current.ArtworkCacheLimitMb = Math.Clamp(v, 0, 4096));
        if (_macNotifyBox is not null)
            _macNotifyBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.MacSystemNotificationsEnabled = _macNotifyBox.IsChecked == true);

        if (_exportSettingsButton is not null)
            _exportSettingsButton.Click += async (_, _) => await ExportSettingsAsync();
        if (_importSettingsButton is not null)
            _importSettingsButton.Click += async (_, _) => await ImportSettingsAsync();

        if (_dndEnabledBox is not null)
            _dndEnabledBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.DoNotDisturbEnabled = _dndEnabledBox.IsChecked == true);
        if (_dndManualBox is not null)
            _dndManualBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.DoNotDisturbManual = _dndManualBox.IsChecked == true);
        BindIntBox(_dndStartHourBox, v => _settings.Current.DoNotDisturbStartHour = Math.Clamp(v, 0, 23));
        BindIntBox(_dndStartMinuteBox, v => _settings.Current.DoNotDisturbStartMinute = Math.Clamp(v, 0, 59));
        BindIntBox(_dndEndHourBox, v => _settings.Current.DoNotDisturbEndHour = Math.Clamp(v, 0, 23));
        BindIntBox(_dndEndMinuteBox, v => _settings.Current.DoNotDisturbEndMinute = Math.Clamp(v, 0, 59));

        BindTextBox(_weatherCityBox, v => _settings.Current.WeatherCity = v.Trim());
        if (_weatherIdleBox is not null)
            _weatherIdleBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.Components.WeatherWhenIdle = _weatherIdleBox.IsChecked == true);
        if (_weatherPlayingBox is not null)
            _weatherPlayingBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.Components.WeatherWhenPlaying = _weatherPlayingBox.IsChecked == true);
        if (_weatherHourlyBox is not null)
            _weatherHourlyBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.WeatherShowHourly = _weatherHourlyBox.IsChecked == true);
        if (_weatherAirQualityBox is not null)
            _weatherAirQualityBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.WeatherShowAirQuality = _weatherAirQualityBox.IsChecked == true);
        if (_weatherSunTimesBox is not null)
            _weatherSunTimesBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.WeatherShowSunTimes = _weatherSunTimesBox.IsChecked == true);

        BindCheckBox(_cpuIdleBox, v => _settings.Current.Components.CpuWhenIdle = v);
        BindCheckBox(_cpuPlayingBox, v => _settings.Current.Components.CpuWhenPlaying = v);
        BindCheckBox(_ramIdleBox, v => _settings.Current.Components.RamWhenIdle = v);
        BindCheckBox(_ramPlayingBox, v => _settings.Current.Components.RamWhenPlaying = v);
        BindCheckBox(_gpuIdleBox, v => _settings.Current.Components.GpuWhenIdle = v);
        BindCheckBox(_gpuPlayingBox, v => _settings.Current.Components.GpuWhenPlaying = v);
        BindCheckBox(_netIdleBox, v => _settings.Current.Components.NetWhenIdle = v);
        BindCheckBox(_netPlayingBox, v => _settings.Current.Components.NetWhenPlaying = v);
        BindCheckBox(_diskIdleBox, v => _settings.Current.Components.DiskWhenIdle = v);
        BindCheckBox(_diskPlayingBox, v => _settings.Current.Components.DiskWhenPlaying = v);
        BindCheckBox(_batteryIdleBox, v => _settings.Current.Components.BatteryWhenIdle = v);
        BindCheckBox(_batteryPlayingBox, v => _settings.Current.Components.BatteryWhenPlaying = v);

        if (_hotkeysEnabledBox is not null)
            _hotkeysEnabledBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.GlobalHotkeysEnabled = _hotkeysEnabledBox.IsChecked == true);
        if (_quickLauncherEnabledBox is not null)
            _quickLauncherEnabledBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.QuickLauncherEnabled = _quickLauncherEnabledBox.IsChecked == true);
        BindTextBox(_hotkeyToggleBox, v => _settings.Current.HotkeyToggleVisible = v.Trim());
        BindTextBox(_hotkeyPlayPauseBox, v => _settings.Current.HotkeyPlayPause = v.Trim());
        BindTextBox(_hotkeyNextBox, v => _settings.Current.HotkeyNext = v.Trim());
        BindTextBox(_hotkeyPrevBox, v => _settings.Current.HotkeyPrev = v.Trim());
        BindTextBox(_hotkeyExpandBox, v => _settings.Current.HotkeyExpand = v.Trim());
        BindTextBox(_hotkeyLauncherBox, v => _settings.Current.HotkeyLauncher = v.Trim());

        if (_lyricsSourceBox is not null)
            _lyricsSourceBox.SelectionChanged += (_, _) => Apply(() => _settings.Current.LyricsPreferredSource = _lyricsSourceBox.SelectedIndex switch
            {
                1 => "Local",
                2 => "Amll",
                3 => "Cider",
                4 => "Online",
                _ => "Auto",
            });
        if (_amllBox is not null)
            _amllBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.AmllTtmlEnabled = _amllBox.IsChecked == true);
        if (_onlineLyricsBox is not null)
            _onlineLyricsBox.IsCheckedChanged += (_, _) => Apply(() => _settings.Current.OnlineLyricsEnabled = _onlineLyricsBox.IsChecked == true);
        BindTextBox(_lyricsFolderBox, v => _settings.Current.LyricsFolder = v);
    }

    private static string? NormalizeHexColor(string value)
    {
        var text = (value ?? "").Trim();
        if (!text.StartsWith("#", StringComparison.Ordinal)) text = "#" + text;
        if (text.Length != 4 && text.Length != 7) return null;
        for (var i = 1; i < text.Length; i++)
            if (!Uri.IsHexDigit(text[i])) return null;
        return text.ToUpperInvariant();
    }

    private void BindTextBox(TextBox? box, Action<string> apply)
    {
        if (box is null) return;
        void Commit() => Apply(() => apply(box.Text ?? ""));
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit();
        };
    }

    private void BindCheckBox(CheckBox? box, Action<bool> apply)
    {
        if (box is null) return;
        box.IsCheckedChanged += (_, _) => Apply(() => apply(box.IsChecked == true));
    }

    private void BindIntBox(TextBox? box, Action<int> apply)
    {
        if (box is null) return;
        void Commit()
        {
            if (int.TryParse((box.Text ?? "").Trim(), out var v)) Apply(() => apply(v));
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Commit();
        };
    }

    /// <summary>语言切换后刷新带数字的动态标签、主题预设与历史计数。</summary>
    private void RefreshLocalizedLabels()
    {
        var s = _settings.Current;
        if (_cornerRadiusLabel is not null)
            _cornerRadiusLabel.Text = UiText.F("岛体圆角：{0}", Math.Clamp((int)s.CornerRadius, 16, 40));
        if (_animDurLabel is not null)
            _animDurLabel.Text = UiText.F("动画时长：{0}ms", Math.Clamp(s.IslandAnimationDuration, 300, 1400));
        if (_themePresetBox is not null)
        {
            var selected = _themePresetBox.SelectedIndex;
            var wasLoading = _loading;
            _loading = true;
            _themePresetBox.ItemsSource = ThemePresetLabels;
            _themePresetBox.SelectedIndex = selected;
            _loading = wasLoading;
        }
        UpdateHistoryState();
    }
    /// <summary>应用一次改动并持久化（_loading 时跳过，避免初始化回写）。</summary>
    private void Apply(Action mutate)
    {
        if (_loading) return;
        _settings.Update(_ => mutate());
        RefreshApiStatus();
        UpdateIntegrationHealth();
    }

    private async Task ExportSettingsAsync()
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = UiText.T("导出 WinIslands 设置"),
                SuggestedFileName = "winislands-settings.json",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } },
                },
            });
            if (file is null) return;
            var bytes = Encoding.UTF8.GetBytes(_settings.Export());
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            await stream.WriteAsync(bytes, 0, bytes.Length);
            await stream.FlushAsync();
            if (_importStatusText is not null) _importStatusText.Text = UiText.F("已导出：{0}", file.Name);
        }
        catch (Exception ex)
        {
            if (_importStatusText is not null) _importStatusText.Text = UiText.F("导出失败：{0}", ex.Message);
        }
    }

    private async Task ImportSettingsAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiText.T("导入 WinIslands 设置"),
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } },
                },
            });
            if (files.Count == 0) return;
            string json;
            await using (var stream = await files[0].OpenReadAsync())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                json = await reader.ReadToEndAsync();
            }

            if (!_settings.TryImport(json))
            {
                if (_importStatusText is not null) _importStatusText.Text = UiText.T("导入失败：文件不是有效的 WinIslands 设置。");
                return;
            }

            ApplyThemeVariant(_settings.Current.Theme);
            _api?.SyncWithSettings();
            if (_api is not null) _integrations?.Apply(_settings.Current, _api);
            LoadFromSettings();
            if (_importStatusText is not null) _importStatusText.Text = UiText.F("已导入：{0}", files[0].Name);
        }
        catch (Exception ex)
        {
            if (_importStatusText is not null) _importStatusText.Text = UiText.F("导入失败：{0}", ex.Message);
        }
    }

    // ── 插件管理 ─────────────────────────────────────────────

    private sealed class PluginRow
    {
        public PluginManifest? Manifest { get; init; }
        public string Title { get; init; } = "";
        public string Subtitle { get; init; } = "";
        public string Health { get; init; } = "";
        public string State { get; init; } = "";
    }

    private void SetupPluginsPanel()
    {
        if (_plugins is not null)
        {
            _plugins.PluginsReloaded += (_, _) => Dispatcher.UIThread.Post(RefreshPluginList);
            _plugins.ComponentsChanged += (_, _) => Dispatcher.UIThread.Post(RefreshPluginList);
        }
        _updater.NewVersionAvailable += (version, _) => Dispatcher.UIThread.Post(() =>
        {
            if (_updateStatusText is not null) _updateStatusText.Text = UiText.F("发现新版本 {0}，点击“打开发布页”下载。", version);
        });

        if (_pluginToggleButton is not null) _pluginToggleButton.Click += (_, _) => ToggleSelectedPlugin();
        if (_pluginRestartButton is not null) _pluginRestartButton.Click += (_, _) => RestartSelectedPlugin();
        if (_pluginExportButton is not null) _pluginExportButton.Click += async (_, _) => await ExportSelectedPluginAsync();
        if (_pluginImportButton is not null) _pluginImportButton.Click += async (_, _) => await ImportPluginAsync();
        if (_pluginReloadButton is not null) _pluginReloadButton.Click += (_, _) =>
        {
            try { _plugins?.Reload(); } catch (Exception ex) { SetPluginStatus(UiText.T("重新扫描失败：") + ex.Message); }
            RefreshPluginList();
        };
        if (_pluginOpenFolderButton is not null) _pluginOpenFolderButton.Click += (_, _) => OpenPluginsFolder();
        if (_pluginMarketButton is not null) _pluginMarketButton.Click += (_, _) => OpenPluginMarket();
        if (_autoRestartOnHangBox is not null) _autoRestartOnHangBox.IsCheckedChanged += (_, _) =>
            Apply(() => _settings.Current.AutoRestartOnHang = _autoRestartOnHangBox.IsChecked == true);
        if (_autoUpdateBox is not null) _autoUpdateBox.IsCheckedChanged += (_, _) =>
            Apply(() => _settings.Current.AutoUpdateCheck = _autoUpdateBox.IsChecked == true);
        if (_checkUpdateButton is not null) _checkUpdateButton.Click += async (_, _) => await CheckForUpdatesAsync();
        if (_openReleasesButton is not null) _openReleasesButton.Click += (_, _) => OpenUrl(UpdaterService.ReleasesPage);
        if (_downloadUpdateButton is not null) _downloadUpdateButton.Click += async (_, _) => await DownloadUpdateAsync();

        RefreshPluginList();
    }

    /// <summary>把当前插件清单映射为列表行；随时可从后台事件触发（内部已切回 UI 线程调用）。</summary>
    private void RefreshPluginList()
    {
        if (_pluginsList is null) return;
        var rows = new List<PluginRow>();
        if (_plugins is not null)
        {
            foreach (var p in _plugins.Plugins.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            {
                var health = _plugins.GetHealth(p.Id);
                var healthText = health is null
                    ? UiText.T("未运行")
                    : health.IsRunning
                        ? (string.IsNullOrWhiteSpace(health.LastError) ? UiText.T("运行中") : UiText.T("运行中") + " · " + health.LastError)
                        : UiText.T("已停止") + (string.IsNullOrWhiteSpace(health.LastError) ? "" : " · " + health.LastError);
                rows.Add(new PluginRow
                {
                    Manifest = p,
                    Title = string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name,
                    Subtitle = $"{p.Id} · v{p.Version}" + (string.IsNullOrWhiteSpace(p.Author) ? "" : " · " + p.Author),
                    Health = healthText,
                    State = p.Enabled ? UiText.T("已启用") : UiText.T("已停用"),
                });
            }
        }
        _pluginsList.ItemsSource = rows;
        if (_pluginsEmptyText is not null) _pluginsEmptyText.IsVisible = rows.Count == 0;
        if (rows.Count == 0) SetPluginStatus(UiText.T("插件目录：") + AppPaths.PluginsDir);
    }

    private PluginRow? SelectedPlugin() => _pluginsList?.SelectedItem as PluginRow;

    private void ToggleSelectedPlugin()
    {
        if (_plugins is null) return;
        if (SelectedPlugin()?.Manifest is not { } m) { SetPluginStatus(UiText.T("请先选择一个插件。")); return; }
        var nowOn = !m.Enabled;
        var ok = _plugins.SetEnabled(m.Id, nowOn);
        SetPluginStatus(ok ? (nowOn ? UiText.T("已启用") : UiText.T("已停用")) + "：" + m.Name : UiText.T("操作失败：插件可能已被删除。"));
        RefreshPluginList();
    }

    private void RestartSelectedPlugin()
    {
        if (_plugins is null) return;
        if (SelectedPlugin()?.Manifest is not { } m) { SetPluginStatus(UiText.T("请先选择一个插件。")); return; }
        var ok = _plugins.Restart(m.Id);
        SetPluginStatus(ok ? UiText.T("已重启：") + m.Name : UiText.T("重启失败：") + m.Name);
        RefreshPluginList();
    }

    private async Task ImportPluginAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = UiText.T("导入 WinIslands 插件包"),
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("ZIP") { Patterns = new[] { "*.zip" } } },
            });
            if (files.Count == 0) return;
            var path = files[0].TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) { SetPluginStatus(UiText.T("无法读取所选文件路径。")); return; }
            var ok = _plugins?.ImportPlugin(path) ?? false;
            SetPluginStatus(ok ? UiText.T("已导入：") + files[0].Name : UiText.T("导入失败：插件包无效或校验不通过。"));
            if (ok) _plugins?.Reload();
            RefreshPluginList();
        }
        catch (Exception ex) { SetPluginStatus(UiText.T("导入失败：") + ex.Message); }
    }

    private async Task ExportSelectedPluginAsync()
    {
        try
        {
            if (SelectedPlugin()?.Manifest is not { } m) { SetPluginStatus(UiText.T("请先选择一个插件。")); return; }
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = UiText.T("导出插件包"),
                SuggestedFileName = m.Id + ".zip",
                FileTypeChoices = new[] { new FilePickerFileType("ZIP") { Patterns = new[] { "*.zip" } } },
            });
            if (file is null) return;
            var path = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) { SetPluginStatus(UiText.T("无法读取保存路径。")); return; }
            var ok = _plugins?.ExportPlugin(m.Id, path) ?? false;
            SetPluginStatus(ok ? UiText.T("已导出：") + path : UiText.T("导出失败。"));
        }
        catch (Exception ex) { SetPluginStatus(UiText.T("导出失败：") + ex.Message); }
    }

    private void OpenPluginsFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.PluginsDir);
            Process.Start(new ProcessStartInfo
            {
                FileName = "/usr/bin/open",
                UseShellExecute = false,
                ArgumentList = { AppPaths.PluginsDir },
            });
        }
        catch (Exception ex) { SetPluginStatus(UiText.T("打开目录失败：") + ex.Message); }
    }

    private void SetPluginStatus(string text)
    {
        if (_pluginStatusText is not null) _pluginStatusText.Text = text;
    }

    private void OpenThemeMarket()
    {
        try
        {
            if (_themeMarketWindow is null)
            {
                _themeMarketWindow = new ThemeMarketWindow(_settings);
                _themeMarketWindow.Closed += (_, _) => _themeMarketWindow = null;
            }
            if (!_themeMarketWindow.IsVisible) _themeMarketWindow.Show();
            _themeMarketWindow.Activate();
        }
        catch (Exception ex)
        {
            if (_importStatusText is not null) _importStatusText.Text = UiText.T("无法打开主题市场：") + ex.Message;
        }
    }

    private void OpenPluginMarket()
    {
        if (_plugins is null)
        {
            SetPluginStatus(UiText.T("插件服务尚未就绪。"));
            return;
        }
        try
        {
            if (_pluginMarketWindow is null)
            {
                _pluginMarketWindow = new PluginMarketWindow(_plugins);
                _pluginMarketWindow.Closed += (_, _) => _pluginMarketWindow = null;
            }
            if (!_pluginMarketWindow.IsVisible) _pluginMarketWindow.Show();
            _pluginMarketWindow.Activate();
        }
        catch (Exception ex)
        {
            SetPluginStatus(UiText.T("无法打开插件市场：") + ex.Message);
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_updateStatusText is not null) _updateStatusText.Text = UiText.T("正在检查更新…");
        if (_checkUpdateButton is not null) _checkUpdateButton.IsEnabled = false;
        try
        {
            var available = await _updater.CheckAsync();
            if (_updateStatusText is not null)
                _updateStatusText.Text = available
                    ? UiText.T("发现新版本，已在岛内提示；也可点击“打开发布页”下载。")
                    : UiText.F("当前已是最新版本（{0}）。网络不可用时无法确认。", UpdaterService.CurrentVersion());
        }
        catch (Exception ex) { if (_updateStatusText is not null) _updateStatusText.Text = UiText.T("检查失败：") + ex.Message; }
        finally { if (_checkUpdateButton is not null) _checkUpdateButton.IsEnabled = true; }
    }

    /// <summary>应用内下载：按架构选包 → 下载 → SHA-256 校验 → 打开 DMG。</summary>
    private async Task DownloadUpdateAsync()
    {
        if (_downloadUpdateButton is not null) _downloadUpdateButton.IsEnabled = false;
        if (_updateStatusText is not null) _updateStatusText.Text = UiText.T("正在下载更新…");
        try
        {
            var installer = new MacUpdateInstaller();
            var outcome = await installer.DownloadLatestAsync(progress =>
            {
                var percent = (int)Math.Round(progress * 100);
                Dispatcher.UIThread.Post(() =>
                {
                    if (_updateStatusText is not null) _updateStatusText.Text = UiText.F("正在下载更新… {0}%", percent);
                });
            });
            if (_updateStatusText is not null) _updateStatusText.Text = outcome.Message;
        }
        catch (Exception ex)
        {
            if (_updateStatusText is not null) _updateStatusText.Text = UiText.T("下载失败：") + ex.Message;
        }
        finally
        {
            if (_downloadUpdateButton is not null) _downloadUpdateButton.IsEnabled = true;
        }
    }
    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "/usr/bin/open",
                UseShellExecute = false,
                ArgumentList = { url },
            });
        }
        catch (Exception ex) { AppLogger.Warn($"open url failed: {ex.Message}"); }
    }

    private void SetupIntegrationPanel()
    {
        UpdateLanControls();
        UpdatePairingStatus();
        RefreshDevices();
        UpdateIntegrationHealth();
        _integrationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _integrationTimer.Tick += (_, _) =>
        {
            UpdatePairingStatus();
            RefreshDevices();
            UpdateIntegrationHealth();
            RefreshApiStatus();
        };
        _integrationTimer.Start();
    }

    private void UpdateLanControls()
    {
        var lan = _settings.Current.IslandApiAllowLan;
        if (_buttonPairCode is not null) _buttonPairCode.IsEnabled = lan;
        if (_buttonRemoveDevice is not null) _buttonRemoveDevice.IsEnabled = lan;
    }

    private void UpdatePairingStatus()
    {
        var s = _settings.Current;
        var left = s.IslandApiPairingExpiresAt - DateTime.Now;
        var active = !string.IsNullOrWhiteSpace(s.IslandApiPairingCode) && left > TimeSpan.Zero;
        if (_pairCodeText is not null)
            _pairCodeText.Text = active ? s.IslandApiPairingCode : "· · · · · ·";
        if (_pairStatusText is not null)
            _pairStatusText.Text = active ? UiText.F("剩余 {0} 秒", (int)Math.Ceiling(left.TotalSeconds)) : "";
    }

    private void GeneratePairCode()
    {
        if (!_settings.Current.IslandApiAllowLan)
        {
            if (_pairStatusText is not null) _pairStatusText.Text = UiText.T("请先开启局域网访问");
            return;
        }
        var code = System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        _settings.Update(s =>
        {
            s.IslandApiPairingCode = code;
            s.IslandApiPairingExpiresAt = DateTime.Now.AddMinutes(5);
        });
        UpdatePairingStatus();
        RefreshApiStatus();
    }

    private void RemoveSelectedDevice()
    {
        if (_pairedDevicesList?.SelectedItem is not IslandDeviceRow row || row.Device is null) return;
        var id = row.Device.Id;
        _settings.Update(s => s.IslandApiPairedDevices.RemoveAll(d => d.Id == id));
        _deviceSignature = "";
        RefreshDevices();
    }

    private void RefreshDevices()
    {
        if (_pairedDevicesList is null) return;
        var devices = _settings.Current.IslandApiPairedDevices;
        var signature = string.Join("|", devices.Select(d => $"{d.Id}:{d.LastSeenAt.Ticks}:{d.LastAddress}"));
        if (signature == _deviceSignature) return;
        _deviceSignature = signature;
        var selectedId = (_pairedDevicesList.SelectedItem as IslandDeviceRow)?.Device?.Id;
        var rows = devices.Select(d => new IslandDeviceRow
        {
            Name = string.IsNullOrWhiteSpace(d.Name) ? UiText.T("移动设备") : d.Name,
            Detail = UiText.F("{0} · 最近 {1}", d.LastAddress, d.LastSeenAt == DateTime.MinValue ? "—" : d.LastSeenAt.ToString("MM-dd HH:mm")),
            Device = d,
        }).ToList();
        _pairedDevicesList.ItemsSource = rows;
        if (selectedId is not null)
            _pairedDevicesList.SelectedItem = rows.FirstOrDefault(r => r.Device?.Id == selectedId);
    }

    private void UpdateIntegrationHealth()
    {
        if (_mqttStatusText is not null)
        {
            if (_integrations is null) _mqttStatusText.Text = UiText.T("集成服务不可用");
            else if (!_integrations.MqttConfigured) _mqttStatusText.Text = UiText.T("未启用 MQTT");
            else if (_integrations.MqttConnected) _mqttStatusText.Text = UiText.T("MQTT 已连接");
            else
            {
                var err = _integrations.MqttLastError;
                _mqttStatusText.Text = UiText.T("MQTT 重连中") + (string.IsNullOrWhiteSpace(err) ? "" : " · " + CompactStatus(err));
            }
        }
        if (_buttonTestMqtt is not null) _buttonTestMqtt.IsEnabled = !_integrationTestRunning;
        if (_buttonTestWebhook is not null) _buttonTestWebhook.IsEnabled = !_integrationTestRunning;
    }

    private static string CompactStatus(string text)
        => text.Length <= 120 ? text : text[..117] + "…";

    private static string? FindLanAddress()
    {
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                    or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                    return ip;
                }
            }
        }
        catch { /* no network */ }
        return null;
    }

    private async Task TestWebhookAsync()
    {
        if (_integrations is null) return;
        _integrationTestRunning = true;
        UpdateIntegrationHealth();
        if (_webhookStatusText is not null) _webhookStatusText.Text = UiText.T("正在发送测试…");
        try
        {
            var result = await _integrations.TestWebhookAsync(_settings.Current);
            if (_webhookStatusText is not null)
                _webhookStatusText.Text = (result.Success ? UiText.T("成功：") : UiText.T("失败：")) + CompactStatus(result.Message);
        }
        catch (Exception ex)
        {
            if (_webhookStatusText is not null) _webhookStatusText.Text = UiText.T("失败：") + CompactStatus(ex.Message);
        }
        finally
        {
            _integrationTestRunning = false;
            UpdateIntegrationHealth();
        }
    }

    private async Task TestMqttAsync()
    {
        if (_integrations is null) return;
        _integrationTestRunning = true;
        UpdateIntegrationHealth();
        if (_mqttStatusText is not null) _mqttStatusText.Text = UiText.T("正在连接测试…");
        try
        {
            var result = await _integrations.TestMqttAsync(_settings.Current);
            if (_mqttStatusText is not null)
                _mqttStatusText.Text = (result.Success ? UiText.T("成功：") : UiText.T("失败：")) + CompactStatus(result.Message);
        }
        catch (Exception ex)
        {
            if (_mqttStatusText is not null) _mqttStatusText.Text = UiText.T("失败：") + CompactStatus(ex.Message);
        }
        finally
        {
            _integrationTestRunning = false;
            UpdateIntegrationHealth();
        }
    }

    private void RestartApiIfNeeded()
    {
        if (_api is null) return;
        try
        {
            _api.SyncWithSettings();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Island API restart failed: {ex.Message}");
        }
        RefreshApiStatus();
    }

    private void RefreshApiStatus()
    {
        if (_apiStatusText is null) return;
        if (_api is null)
        {
            _apiStatusText.Text = "";
            return;
        }
        if (!_api.IsRunning)
        {
            _apiStatusText.Text = UiText.T("已停止（启用后立即生效）");
            return;
        }
        var port = _api.RunningPort > 0 ? _api.RunningPort : _settings.Current.IslandApiPort;
        if (_api.RunningLan)
        {
            var ip = FindLanAddress();
            _apiStatusText.Text = ip is null
                ? UiText.F("运行中：http://127.0.0.1:{0}（局域网已开启，但未找到可用地址）", port)
                : UiText.F("运行中：http://{0}:{1}（局域网）", ip, port);
        }
        else
        {
            _apiStatusText.Text = UiText.F("运行中：http://127.0.0.1:{0}", port);
        }
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = _settings.Current;
        if (_langBox is not null) _langBox.SelectedIndex = s.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (_themeBox is not null) _themeBox.SelectedIndex = s.Theme switch { ThemeMode.Light => 1, ThemeMode.Dark => 2, _ => 0 };
        if (_themePresetBox is not null)
            _themePresetBox.SelectedIndex = Math.Max(0, Array.FindIndex(ThemePresetKeys,
                key => string.Equals(key, s.ThemePreset, StringComparison.OrdinalIgnoreCase)));
        if (_accentColorBox is not null) _accentColorBox.Text = s.AccentColor;
        if (_cornerRadiusSlider is not null) _cornerRadiusSlider.Value = Math.Clamp(s.CornerRadius, 16, 40);
        if (_cornerRadiusLabel is not null) _cornerRadiusLabel.Text = UiText.F("岛体圆角：{0}", Math.Clamp((int)s.CornerRadius, 16, 40));
        if (_posBox is not null) _posBox.SelectedIndex = s.Position == IslandPosition.Right ? 1 : 0;
        if (_monitorBox is not null) _monitorBox.SelectedIndex = s.Monitor switch
        {
            MonitorSelection.All => 1,
            MonitorSelection.Index => 2,
            _ => 0,
        };
        if (_monitorIndexBox is not null) _monitorIndexBox.Text = Math.Clamp(s.MonitorIndex, 0, 15).ToString();
        if (_lowPowerBox is not null) _lowPowerBox.IsChecked = s.LowPowerMode;
        if (_artworkCacheLimitBox is not null) _artworkCacheLimitBox.Text = Math.Clamp(s.ArtworkCacheLimitMb, 0, 4096).ToString();
        if (_macNotifyBox is not null) _macNotifyBox.IsChecked = s.MacSystemNotificationsEnabled;
        if (_dndEnabledBox is not null) _dndEnabledBox.IsChecked = s.DoNotDisturbEnabled;
        if (_dndManualBox is not null) _dndManualBox.IsChecked = s.DoNotDisturbManual;
        if (_dndStartHourBox is not null) _dndStartHourBox.Text = Math.Clamp(s.DoNotDisturbStartHour, 0, 23).ToString();
        if (_dndStartMinuteBox is not null) _dndStartMinuteBox.Text = Math.Clamp(s.DoNotDisturbStartMinute, 0, 59).ToString();
        if (_dndEndHourBox is not null) _dndEndHourBox.Text = Math.Clamp(s.DoNotDisturbEndHour, 0, 23).ToString();
        if (_dndEndMinuteBox is not null) _dndEndMinuteBox.Text = Math.Clamp(s.DoNotDisturbEndMinute, 0, 59).ToString();
        if (_weatherCityBox is not null) _weatherCityBox.Text = s.WeatherCity;
        if (_weatherIdleBox is not null) _weatherIdleBox.IsChecked = s.Components.WeatherWhenIdle;
        if (_weatherPlayingBox is not null) _weatherPlayingBox.IsChecked = s.Components.WeatherWhenPlaying;
        if (_weatherHourlyBox is not null) _weatherHourlyBox.IsChecked = s.WeatherShowHourly;
        if (_weatherAirQualityBox is not null) _weatherAirQualityBox.IsChecked = s.WeatherShowAirQuality;
        if (_weatherSunTimesBox is not null) _weatherSunTimesBox.IsChecked = s.WeatherShowSunTimes;
        if (_cpuIdleBox is not null) _cpuIdleBox.IsChecked = s.Components.CpuWhenIdle;
        if (_cpuPlayingBox is not null) _cpuPlayingBox.IsChecked = s.Components.CpuWhenPlaying;
        if (_ramIdleBox is not null) _ramIdleBox.IsChecked = s.Components.RamWhenIdle;
        if (_ramPlayingBox is not null) _ramPlayingBox.IsChecked = s.Components.RamWhenPlaying;
        if (_gpuIdleBox is not null) _gpuIdleBox.IsChecked = s.Components.GpuWhenIdle;
        if (_gpuPlayingBox is not null) _gpuPlayingBox.IsChecked = s.Components.GpuWhenPlaying;
        if (_netIdleBox is not null) _netIdleBox.IsChecked = s.Components.NetWhenIdle;
        if (_netPlayingBox is not null) _netPlayingBox.IsChecked = s.Components.NetWhenPlaying;
        if (_diskIdleBox is not null) _diskIdleBox.IsChecked = s.Components.DiskWhenIdle;
        if (_diskPlayingBox is not null) _diskPlayingBox.IsChecked = s.Components.DiskWhenPlaying;
        if (_batteryIdleBox is not null) _batteryIdleBox.IsChecked = s.Components.BatteryWhenIdle;
        if (_batteryPlayingBox is not null) _batteryPlayingBox.IsChecked = s.Components.BatteryWhenPlaying;
        if (_hotkeysEnabledBox is not null) _hotkeysEnabledBox.IsChecked = s.GlobalHotkeysEnabled;
        if (_hotkeyToggleBox is not null) _hotkeyToggleBox.Text = s.HotkeyToggleVisible;
        if (_hotkeyPlayPauseBox is not null) _hotkeyPlayPauseBox.Text = s.HotkeyPlayPause;
        if (_hotkeyNextBox is not null) _hotkeyNextBox.Text = s.HotkeyNext;
        if (_hotkeyPrevBox is not null) _hotkeyPrevBox.Text = s.HotkeyPrev;
        if (_hotkeyExpandBox is not null) _hotkeyExpandBox.Text = s.HotkeyExpand;
        if (_hotkeyLauncherBox is not null) _hotkeyLauncherBox.Text = s.HotkeyLauncher;
        if (_quickLauncherEnabledBox is not null) _quickLauncherEnabledBox.IsChecked = s.QuickLauncherEnabled;
        if (_autoLowPowerBox is not null) _autoLowPowerBox.IsChecked = s.AutoLowPowerOnBattery;
        if (_reduceMotionBox is not null) _reduceMotionBox.IsChecked = s.ReduceMotion;
        if (_launcherCalculatorBox is not null) _launcherCalculatorBox.IsChecked = s.LauncherCalculatorEnabled;
        if (_launcherUnitConvertBox is not null) _launcherUnitConvertBox.IsChecked = s.LauncherUnitConvertEnabled;
        if (_launcherClipboardBox is not null) _launcherClipboardBox.IsChecked = s.LauncherClipboardEnabled;
        if (_launcherWindowSwitchBox is not null) _launcherWindowSwitchBox.IsChecked = s.LauncherWindowSwitchEnabled;
        if (_animBox is not null) _animBox.SelectedIndex = (s.AnimationStyle ?? "Spring") switch
        {
            "Soft" => 1,
            "Elastic" => 2,
            "Fade" => 3,
            _ => 0,
        };
        if (_animDurSlider is not null) _animDurSlider.Value = Math.Clamp(s.IslandAnimationDuration, 300, 1400);
        if (_animDurLabel is not null) _animDurLabel.Text = UiText.F("动画时长：{0}ms", Math.Clamp(s.IslandAnimationDuration, 300, 1400));
        if (_doubleClickBox is not null) _doubleClickBox.SelectedIndex = (s.DoubleClickAction ?? "PlayPause") switch
        {
            "OpenSettings" => 1,
            "None" => 2,
            _ => 0,
        };
        if (_hideNoMediaBox is not null) _hideNoMediaBox.IsChecked = s.HideWhenNoMedia;
        if (_alwaysVisibleBox is not null) _alwaysVisibleBox.IsChecked = s.IslandAlwaysVisible;
        if (_hoverExpandBox is not null) _hoverExpandBox.IsChecked = s.HoverExpandEnabled;
        if (_hoverExpandDelayBox is not null) _hoverExpandDelayBox.Text = Math.Clamp(s.HoverExpandDelayMs, 0, 1500).ToString();
        if (_hoverCollapseDelayBox is not null) _hoverCollapseDelayBox.Text = Math.Clamp(s.HoverCollapseDelayMs, 0, 2000).ToString();
        if (_ciderEnabledBox is not null) _ciderEnabledBox.IsChecked = s.CiderEnabled;
        if (_ciderPortBox is not null) _ciderPortBox.Text = s.CiderPort.ToString();
        if (_ciderTokenBox is not null) _ciderTokenBox.Text = s.CiderToken;
        if (_apiEnabledBox is not null) _apiEnabledBox.IsChecked = s.IslandApiEnabled;
        if (_apiPortBox is not null) _apiPortBox.Text = s.IslandApiPort.ToString();
        if (_apiTokenBox is not null) _apiTokenBox.Text = s.IslandApiToken;
        if (_apiDurationBox is not null) _apiDurationBox.Text = s.IslandApiDefaultDuration.ToString();
        if (_apiLanBox is not null) _apiLanBox.IsChecked = s.IslandApiAllowLan;
        if (_apiLanTokenBox is not null) _apiLanTokenBox.Text = s.IslandApiLanToken;
        if (_webhookEnabledBox is not null) _webhookEnabledBox.IsChecked = s.WebhookEnabled;
        if (_webhookUrlBox is not null) _webhookUrlBox.Text = s.WebhookUrl;
        if (_webhookSecretBox is not null) _webhookSecretBox.Text = s.WebhookSecret;
        if (_mqttEnabledBox is not null) _mqttEnabledBox.IsChecked = s.MqttEnabled;
        if (_mqttHostBox is not null) _mqttHostBox.Text = s.MqttHost;
        if (_mqttPortBox is not null) _mqttPortBox.Text = s.MqttPort.ToString();
        if (_mqttUserBox is not null) _mqttUserBox.Text = s.MqttUser;
        if (_mqttPasswordBox is not null) _mqttPasswordBox.Text = s.MqttPassword;
        if (_mqttBaseTopicBox is not null) _mqttBaseTopicBox.Text = s.MqttBaseTopic;
        if (_haDiscoveryBox is not null) _haDiscoveryBox.IsChecked = s.HomeAssistantDiscoveryEnabled;
        if (_lyricsSourceBox is not null) _lyricsSourceBox.SelectedIndex = (s.LyricsPreferredSource ?? "Auto").ToUpperInvariant() switch
        {
            "LOCAL" => 1,
            "AMLL" => 2,
            "CIDER" => 3,
            "ONLINE" => 4,
            _ => 0,
        };
        if (_amllBox is not null) _amllBox.IsChecked = s.AmllTtmlEnabled;
        if (_onlineLyricsBox is not null) _onlineLyricsBox.IsChecked = s.OnlineLyricsEnabled;
        if (_lyricsFolderBox is not null) _lyricsFolderBox.Text = s.LyricsFolder;
        if (_autoUpdateBox is not null) _autoUpdateBox.IsChecked = s.AutoUpdateCheck;
        if (_autoRestartOnHangBox is not null) _autoRestartOnHangBox.IsChecked = s.AutoRestartOnHang;
        _loading = false;
        UpdateLanControls();
        UpdatePairingStatus();
        _deviceSignature = "";
        RefreshDevices();
        RefreshApiStatus();
        UpdateIntegrationHealth();
    }

    private static readonly string[] ThemePresetKeys =
    {
        "Default", "Ocean", "Forest", "Sunset", "Neon", "Mono", "Grape", "Sky", "Rose",
        "Amber", "Lime", "Teal", "Lavender", "Crimson", "Midnight", "Coffee", "Sakura",
        "Aurora", "Custom",
    };

    private static string[] ThemePresetLabels => ThemePresetLabelKeys.Select(UiText.T).ToArray();

    private static readonly string[] ThemePresetLabelKeys =
    {
        "默认（深色玻璃）", "海洋", "森林", "日落", "霓虹", "单色", "葡萄", "天空", "玫瑰",
        "琥珀", "青柠", "青绿", "薰衣草", "绯红", "午夜", "咖啡", "樱花", "极光", "自定义",
    };

    /// <summary>主题即时生效（岛内固定深色；应用窗口随主题）。</summary>
    public static void ApplyThemeVariant(ThemeMode mode)
    {
        if (Application.Current is null) return;
        Application.Current.RequestedThemeVariant = mode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }
}





