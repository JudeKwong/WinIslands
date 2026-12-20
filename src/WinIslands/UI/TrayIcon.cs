using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using WinIslands.Glass;
using WinIslands.Services;
using ThemeMode = WinIslands.Services.ThemeMode;

namespace WinIslands.UI;

/// <summary>
/// System tray icon with a WPF glass context menu (same style as the island menu).
/// Uses a hidden off-screen host window to place the menu at the cursor.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly MenuItem _showHideItem;
    private readonly MenuItem _lyricsItem;
    private readonly MenuItem _lyricsEditorItem;
    private readonly MenuItem _autoStartItem;
    private readonly MenuItem _dndItem;
    private readonly MenuItem _updateItem;
    private readonly MenuItem _pluginManagerItem;
    private readonly MenuItem _pluginsItem;
    private readonly MenuItem _logsItem;
    private readonly MenuItem _settingsItem;
    private readonly MenuItem _exitItem;
    private readonly SettingsService _settings;
    private readonly ContextMenu _menu;
    private readonly MenuGlass _menuGlass;
    private readonly Window _menuHost;

    public TrayIcon(SettingsService settings)
    {
        _settings = settings;

        // 隐藏宿主窗口：用于承载 WPF ContextMenu 并在鼠标处弹出
        _menuHost = new Window
        {
            Width = 1, Height = 1,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            ShowInTaskbar = false,
            Opacity = 0,
            Left = -20000, Top = -20000,
        };
        _menuHost.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/UI/MenuStyle.xaml"),
        });

        _menu = new ContextMenu
        {
            PlacementTarget = _menuHost,
            Placement = PlacementMode.MousePoint,
        };

        _menu.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/UI/MenuStyle.xaml"),
        });

        ApplyMenuTheme(_menuHost);
        _menuHost.Show(); // 创建句柄并保持（屏外透明）

        // 托盘菜单与灵动岛菜单共用同一套液态玻璃：菜单是文字表面，材质由 GlassMaterials 压得更实。
        _menuGlass = new MenuGlass(_menu, tint =>
            GlassMode.IsEnabled(_settings.Current.LiquidGlassMode)
                ? GlassMaterials.Build(_settings.Current, GlassSurfaceKind.Menu, tint)
                : null);

        _showHideItem = new MenuItem { Header = Localization.Get("ShowHide") };
        _showHideItem.Click += (_, _) => ShowHideRequested?.Invoke(this, EventArgs.Empty);

        _lyricsItem = new MenuItem { Header = Localization.Get("LyricsWindow") };
        _lyricsItem.Click += (_, _) => ToggleLyricsRequested?.Invoke(this, EventArgs.Empty);

        _lyricsEditorItem = new MenuItem { Header = Localization.Get("Tray_LyricsEditor") };
        _lyricsEditorItem.Click += (_, _) => LyricsEditorRequested?.Invoke(this, EventArgs.Empty);

        _autoStartItem = new MenuItem
        {
            Header = Localization.Get("AutoStart"),
            IsCheckable = true,
            IsChecked = AutoStart.IsEnabled(),
        };
        _autoStartItem.Click += (_, _) => AutoStartRequested?.Invoke(this, EventArgs.Empty);

        _dndItem = new MenuItem
        {
            Header = Localization.Get("Tray_Dnd"),
            IsCheckable = true,
            IsChecked = DoNotDisturb.IsActive(_settings.Current),
        };
        _dndItem.Click += (_, _) => DoNotDisturbRequested?.Invoke(this, EventArgs.Empty);

        _updateItem = new MenuItem { Header = Localization.Get("Tray_CheckUpdates") };
        _updateItem.Click += (_, _) => UpdateRequested?.Invoke(this, EventArgs.Empty);

        _pluginManagerItem = new MenuItem { Header = Localization.Get("Tray_PluginManager") };
        _pluginManagerItem.Click += (_, _) => PluginManagerRequested?.Invoke(this, EventArgs.Empty);

        _pluginsItem = new MenuItem { Header = Localization.Get("Tray_Plugins") };
        _pluginsItem.Click += (_, _) => PluginsRequested?.Invoke(this, EventArgs.Empty);

        _logsItem = new MenuItem { Header = Localization.Get("Tray_Logs") };
        _logsItem.Click += (_, _) => LogsRequested?.Invoke(this, EventArgs.Empty);

        _settingsItem = new MenuItem { Header = Localization.Get("Settings") };
        _settingsItem.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        _exitItem = new MenuItem { Header = Localization.Get("Exit") };
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu.Items.Add(_showHideItem);
        _menu.Items.Add(_lyricsItem);
        _menu.Items.Add(_lyricsEditorItem);
        _menu.Items.Add(_autoStartItem);
        _menu.Items.Add(_dndItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_updateItem);
        _menu.Items.Add(_pluginManagerItem);
        _menu.Items.Add(_pluginsItem);
        _menu.Items.Add(_logsItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_settingsItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_exitItem);

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Text = "WinIslands",
            Icon = LoadIcon(),
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ShowHideRequested?.Invoke(this, EventArgs.Empty);
        _icon.MouseUp += (s, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                _menu.Placement = PlacementMode.MousePoint;
                _menu.IsOpen = true;
            }
        };

        Localization.LanguageChanged += (_, _) => RefreshText();
        _settings.Changed += (_, _) =>
        {
            ApplyMenuTheme(_menuHost);
            _dndItem.IsChecked = DoNotDisturb.IsActive(_settings.Current);
        };
        RefreshText();
    }

    public event EventHandler? ShowHideRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ToggleLyricsRequested;
    public event EventHandler? LyricsEditorRequested;
    public event EventHandler? AutoStartRequested;
    public event EventHandler? DoNotDisturbRequested;
    public event EventHandler? UpdateRequested;
    public event EventHandler? PluginManagerRequested;
    public event EventHandler? PluginsRequested;
    public event EventHandler? LogsRequested;
    public event EventHandler? ExitRequested;

    public void SetLyricsChecked(bool on) => _lyricsItem.IsChecked = on;
    public void SetAutoStartChecked(bool on) => _autoStartItem.IsChecked = on;
    public void SetDoNotDisturbChecked(bool on) => _dndItem.IsChecked = on;

    /// <summary>Show a transient balloon notification (used sparingly).</summary>
    public void Notify(string title, string text)
    {
        try
        {
            _icon.BalloonTipTitle = title;
            _icon.BalloonTipText = text;
            _icon.ShowBalloonTip(2000);
        }
        catch { /* ignore */ }
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/winislands.ico"))?.Stream;
            if (stream is not null) return new System.Drawing.Icon(stream);
        }
        catch { /* fall through */ }

        return System.Drawing.SystemIcons.Application;
    }

    private void RefreshText()
    {
        _showHideItem.Header = Localization.Get("ShowHide");
        _lyricsItem.Header = Localization.Get("LyricsWindow");
        _lyricsEditorItem.Header = Localization.Get("Tray_LyricsEditor");
        _autoStartItem.Header = Localization.Get("AutoStart");
        _dndItem.Header = Localization.Get("Tray_Dnd");
        _updateItem.Header = Localization.Get("Tray_CheckUpdates");
        _pluginManagerItem.Header = Localization.Get("Tray_PluginManager");
        _pluginsItem.Header = Localization.Get("Tray_Plugins");
        _logsItem.Header = Localization.Get("Tray_Logs");
        _settingsItem.Header = Localization.Get("Settings");
        _exitItem.Header = Localization.Get("Exit");
        _dndItem.IsChecked = DoNotDisturb.IsActive(_settings.Current);
    }

    /// <summary>按当前主题给托盘菜单设置实色配色（与灵动岛菜单一致）。</summary>
    private void ApplyMenuTheme(Window host)
    {
        var dark = _settings.Current.Theme switch
        {
            ThemeMode.Light => false,
            ThemeMode.Dark => true,
            _ => ThemeHelper.IsSystemDark(),
        };
        SolidColorBrush bg, border, text, hover;
        if (dark)
        {
            bg = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x22));
            border = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            text = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xFA));
            hover = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        }
        else
        {
            bg = new SolidColorBrush(Color.FromRgb(0xF7, 0xF8, 0xFC));
            border = new SolidColorBrush(Color.FromArgb(0x28, 0x00, 0x00, 0x00));
            text = new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x24));
            hover = new SolidColorBrush(Color.FromArgb(0x1C, 0x00, 0x00, 0x00));
        }
        bg.Freeze(); border.Freeze(); text.Freeze(); hover.Freeze();

        void Set(string key, object value)
        {
            host.Resources[key] = value;
            _menu.Resources[key] = value;
        }

        Set("MenuBgBrush", bg);
        Set("MenuBorderBrush", border);
        Set("MenuTextBrush", text);
        Set("MenuHoverBrush", hover);

        _menu.Background = bg;
        _menu.Foreground = text;
        _menu.BorderBrush = border;
    }
    public void Dispose()
    {
        _menuGlass.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        try { _menuHost.Close(); } catch { /* ignore */ }
    }
}
