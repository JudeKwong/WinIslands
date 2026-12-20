using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using WinIslands.Services;

namespace WinIslands.UI;

public partial class IslandWindow
{
    // 歌词样式直通：展开歌词使用固定度量；
    // standalone lyrics continue to expose the user-adjustable settings.
    // 展开态使用紧凑的视觉歌词度量。
    // Divide by FontScale because Card.LayoutTransform also scales the whole island;
    // this keeps the rendered text at the reference 10px/12px visual size.
    // Standalone lyrics continue to use the user's larger font-size settings.
    private const double ReferenceLyricBaseFontSize = 9.5;
    private const double ReferenceLyricCurrentFontSize = 11.0;
    private const double ReferenceLyricTextLineHeight = 12.0;
    private const double ReferenceLyricRowPadding = 0.5;
    private const double ReferenceLyricTranslationFontSize = 7.5;
    private const double ReferenceLyricsStatusFontSize = 9.5;
    public double LyricBaseFontSize => ReferenceLyricBaseFontSize / FontScale;
    public double LyricCurrentFontSize => ReferenceLyricCurrentFontSize / FontScale;
    public double LyricLineHeight => ReferenceLyricTextLineHeight / FontScale;
    public Thickness LyricLineMargin => new(0, ReferenceLyricRowPadding / FontScale, 0, ReferenceLyricRowPadding / FontScale);
    public double LyricTranslationFontSize => ReferenceLyricTranslationFontSize / FontScale;
    public double LyricsStatusFontSize => ReferenceLyricsStatusFontSize / FontScale;
    public double LyricKaraokeSpeed => Math.Clamp(_settings.Current.KaraokeSpeed, 0.2, 3.0);

    private static System.Windows.Media.Color BrushColor(Brush b) => (b as SolidColorBrush)?.Color ?? System.Windows.Media.Colors.White;
    private Brush? _cmpLyricBaseCache;
    private Brush? _cmpLyricHlCache;
    private bool _cmpLyricDark;
    private string _cmpLyricBaseHex = string.Empty;
    private string _cmpLyricHlHex = string.Empty;

    private static Brush FreezeBrush(System.Windows.Media.Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    /// <summary>紧凑态胶囊的底色：歌词取色以它为参照。</summary>
    private System.Windows.Media.Color CompactBackdropColor()
    {
        if (CardBackground is System.Windows.Media.SolidColorBrush solid) return solid.Color;
        return _theme.IsDark ? System.Windows.Media.Colors.Black : System.Windows.Media.Colors.White;
    }

    private static double Luminance(System.Windows.Media.Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>前景半透明时先与背景合成，再算实际看到的对比度。</summary>
    private static double ContrastRatio(System.Windows.Media.Color fg, System.Windows.Media.Color bg)
    {
        var a = fg.A / 255.0;
        var blended = System.Windows.Media.Color.FromRgb(
            (byte)Math.Round(a * fg.R + (1 - a) * bg.R),
            (byte)Math.Round(a * fg.G + (1 - a) * bg.G),
            (byte)Math.Round(a * fg.B + (1 - a) * bg.B));
        var l1 = Luminance(blended);
        var l2 = Luminance(bg);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static System.Windows.Media.Color ParseHexColor(string? hex, System.Windows.Media.Color fallback)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            try { return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex.Trim()); }
            catch { /* invalid hex -> fallback */ }
        }
        return fallback;
    }
    public Brush ExpandedLyricBaseBrush
    {
        get
        {
            var dark = _theme.IsDark;
            var hex = _settings.Current.LyricBaseColor ?? "";
            if (_cachedExpLyricBase is null || _lyricBrushDark != dark || _cachedLyricBaseHex != hex)
            {
                _lyricBrushDark = dark;
                _cachedLyricBaseHex = hex;
                _cachedExpLyricBase = FreezeBrush(ParseHexColor(hex, BrushColor(_theme.TextSecondary)));
            }
            return _cachedExpLyricBase;
        }
    }
    public Brush ExpandedLyricHighlightBrush
    {
        get
        {
            var dark = _theme.IsDark;
            var hex = _settings.Current.LyricHighlightColor ?? "";
            if (_cachedExpLyricHL is null || _lyricBrushDark != dark || _cachedLyricHLHex != hex)
            {
                _cachedLyricHLHex = hex;
                _cachedExpLyricHL = FreezeBrush(ParseHexColor(hex, BrushColor(_theme.TextPrimary)));
            }
            return _cachedExpLyricHL;
        }
    }
    public Brush CompactLyricBaseBrush
    {
        get
        {
            // 紧凑态歌词与展开态同一个灰：深底用浅灰、浅底用深灰；缓存 brushes，避免每帧 new 出垃圾造成卡顿。
            var dark = Luminance(CompactBackdropColor()) < 0.5;
            var custom = _settings.Current.LyricBaseColor ?? "";
            if (_cmpLyricBaseCache is not null && _cmpLyricDark == dark && _cmpLyricBaseHex == custom)
                return _cmpLyricBaseCache;

            var auto = dark
                ? System.Windows.Media.Color.FromArgb(214, 214, 224, 236)
                : System.Windows.Media.Color.FromArgb(214, 74, 74, 84);
            var color = auto;
            if (!string.IsNullOrWhiteSpace(custom))
            {
                var parsed = ParseHexColor(custom, auto);
                if (parsed.A == 255) parsed = System.Windows.Media.Color.FromArgb(214, parsed.R, parsed.G, parsed.B);
                if (ContrastRatio(parsed, CompactBackdropColor()) >= 4.5) color = parsed;
            }

            _cmpLyricDark = dark;
            _cmpLyricBaseHex = custom;
            _cmpLyricBaseCache = FreezeBrush(color);
            return _cmpLyricBaseCache;
        }
    }
    public Brush CompactLyricHighlightBrush
    {
        get
        {
            var dark = Luminance(CompactBackdropColor()) < 0.5;
            var custom = _settings.Current.LyricHighlightColor ?? "";
            if (_cmpLyricHlCache is not null && _cmpLyricDark == dark && _cmpLyricHlHex == custom)
                return _cmpLyricHlCache;

            var auto = dark
                ? System.Windows.Media.Color.FromArgb(255, 255, 255, 255)
                : System.Windows.Media.Color.FromArgb(255, 16, 16, 20);
            var color = auto;
            if (!string.IsNullOrWhiteSpace(custom))
            {
                var parsed = ParseHexColor(custom, auto);
                if (ContrastRatio(parsed, CompactBackdropColor()) >= 4.5) color = parsed;
            }

            _cmpLyricHlHex = custom;
            _cmpLyricHlCache = FreezeBrush(color);
            return _cmpLyricHlCache;
        }
    }




    // ── 上岛推送卡片主题（#17：第三方可指定 dark / light，auto 跟随应用明暗）──
    /// <summary>推送卡片是否按深色渲染（auto 跟随应用主题）。</summary>
    private bool PushDark() => _vm.ActivePushTheme?.Trim().ToLowerInvariant() switch
    {
        "dark" => true,
        "light" => false,
        _ => _theme.IsDark,
    };

    public Brush PushCardBackground
    {
        get
        {
            var dark = PushDark();
            if (_cachedPushBg is null || _pushDarkCache != dark)
            {
                _pushDarkCache = dark;
                _cachedPushBg = FreezeBrush(dark ? System.Windows.Media.Color.FromArgb(0xE6, 0x1B, 0x1B, 0x26) : System.Windows.Media.Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
            }
            return _cachedPushBg;
        }
    }
    public Brush PushCardBorder
    {
        get
        {
            var dark = PushDark();
            if (_cachedPushBorder is null || _pushDarkCache != dark)
            {
                _cachedPushBorder = FreezeBrush(dark ? System.Windows.Media.Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF) : System.Windows.Media.Color.FromArgb(0x40, 0x00, 0x00, 0x00));
            }
            return _cachedPushBorder;
        }
    }
    public Brush PushCardForeground
    {
        get
        {
            var dark = PushDark();
            if (_cachedPushFg is null || _pushDarkCache != dark)
            {
                _cachedPushFg = FreezeBrush(dark ? System.Windows.Media.Color.FromRgb(0xF2, 0xF2, 0xF7) : System.Windows.Media.Color.FromRgb(0x22, 0x22, 0x2A));
            }
            return _cachedPushFg;
        }
    }
    public Brush PushCardSecondary
    {
        get
        {
            var dark = PushDark();
            if (_cachedPushSecondary is null || _pushDarkCache != dark)
            {
                _cachedPushSecondary = FreezeBrush(dark ? System.Windows.Media.Color.FromArgb(0xCC, 0xC8, 0xC8, 0xD4) : System.Windows.Media.Color.FromArgb(0xCC, 0x55, 0x55, 0x60));
            }
            return _cachedPushSecondary;
        }
    }

    /// <summary>上岛推送主题变化时刷新推送卡片画刷。</summary>
    private void RaisePushThemeProps()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PushCardBackground)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PushCardBorder)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PushCardForeground)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PushCardSecondary)));
    }

    // ── 展开卡片分区块开关（来自设置，绑定到展开内容）──
    // 歌曲相关区域仅在“有媒体播放”时显示；只有上岛推送时展开态以上岛内容为主，避免空歌曲区
    public bool ExpandedShowArtTitle => _vm.HasMedia && _settings.Current.ExpandedShowArtTitle
        && _settings.Current.ExpandedCardStyle != "Hero"; // Hero 大卡片模板下隐藏经典小封面区
    /// <summary>媒体大卡片模板（Hero）：大封面背景 + 歌名/歌手/专辑叠加。</summary>
    public bool ExpandedHeroCard => _vm.HasMedia && _settings.Current.ExpandedCardStyle == "Hero";

    public bool ExpandedShowProgress => _vm.HasMedia && _settings.Current.ExpandedShowProgress;
    public bool ExpandedShowControls => _vm.HasMedia && _settings.Current.ExpandedShowControls;
    public bool ExpandedShowLyrics => _vm.HasMedia && _settings.Current.ExpandedShowLyrics;

    /// <summary>多媒体来源选择器可见性（#3：有媒体且多个会话并存时显示）。</summary>
    public bool MediaSessionPickerVisible => _vm.HasMedia && _vm.HasMultipleSessions;
    /// <summary>歌词来源一键切换按钮可见性（设置中开启「歌词来源切换」后显示，便于快速换源）。</summary>
    public bool LyricSourcePickVisible => _settings.Current.LyricsSourcePick;

    // ── 单行模式：紧凑态所有组件一行显示 ──
    public bool SingleLineMode => _settings.Current.SingleLineMode;
    /// <summary>跑马灯开关（歌名/歌词超宽时横向滚动）。</summary>
    public bool MarqueeEnabled => _settings.Current.MarqueeTextEnabled;
    // 声音波纹：播放中 + 开启波纹设置 + 岛可见才显示（空闲时停止计时器）
    public bool HasWave => IsVisible && _vm.IsVisible && WindowState != WindowState.Minimized && _vm.HasMedia && _vm.IsPlaying && _settings.Current.WaveVisualizerEnabled;

    // 上岛推送内容：单行模式下只显示图标+标题（隐藏正文/进度/按钮）
    public bool PushShowBody => _vm.ActivePushHasBody && !SingleLineMode;
    public bool PushShowProgress => _vm.ActivePushHasProgress && !SingleLineMode;
    public bool PushShowButtons => _vm.ActivePushHasButtons && !SingleLineMode;
    public bool PushShowInput => _vm.HasPushInput && !SingleLineMode;


    /// <summary>刷新展开色层底色为当前主题底色（冻结缓存，避免每帧重建）。</summary>
    private void ApplyExpandTintLayer()
    {
        if (ExpandTintLayer is null) return;
        // 灵动岛本体只使用纯黑/主题色平面，不再叠加毛玻璃折射层。
        // 3.1.8 高对比度：关闭光学层，避免半透明叠加降低可读性。
        if (_theme.IsDaozai || Accessibility.IsHighContrast) { ExpandTintLayer.Opacity = 0; return; }
        var b = new SolidColorBrush(_theme.TintColor);
        b.Freeze();
        ExpandTintLayer.Background = b;
    }

    /// <summary>智能透明度分层：非纯黑主题展开时玻璃层平滑升不透明度，收起回落；
    /// 纯黑灵动岛始终为 0，不叠加任何光学层。动画时长跟随当前动效皮肤。</summary>
    private void AnimateExpandTint(bool expanded)
    {
        if (ExpandTintLayer is null) return;
        var expandTintTarget = _theme.IsDaozai ? 0.0 : (expanded ? ExpandTintTargetOpacity : 0.0);

        _expandTintAnimSb?.Stop();
        _expandTintAnimSb = null;
        if (_settings.Current.ReduceMotion || !IsLoaded)
        {
            ExpandTintLayer.Opacity = expandTintTarget;
            return;
        }

        var (styleEase, styleMs) = GetSizeAnimationStyle(expanded);
        var dur = (int)Math.Clamp(styleMs * 0.72, 200, 900);
        var sb = new Storyboard();
        AddAnim(sb, ExpandTintLayer, UIElement.OpacityProperty, expandTintTarget, dur, styleEase);
        AnimationFrameRate.Apply(sb, _settings.Current.LowPowerMode);
        _expandTintAnimSb = sb;
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_expandTintAnimSb, sb)) return;
            _expandTintAnimSb = null;
            ExpandTintLayer.BeginAnimation(UIElement.OpacityProperty, null);
            ExpandTintLayer.Opacity = expandTintTarget;
        };
        sb.Begin();
    }

    /// <summary>主题切换平滑过渡（1.2.1）：明暗/主题色变化时，卡片背景与边框做 EaseOut 颜色插值，
    /// 避免深浅色切换闪变。封面取色生效时背景由取色渐变接管（已有呼吸动画），跳过背景只动画边框；
    /// ReduceMotion / 未加载时直接切新主题。时长跟随当前动效皮肤，与其他动画节奏一致。</summary>
    private void AnimateThemeColors(System.Windows.Media.Color? prevBg, System.Windows.Media.Color? prevBd)
    {
        try
        {
            var tintActive = _settings.Current.CoverTintBackground && _vm.IsExpanded && _vm.Artwork != null;
            if (!IsLoaded || _settings.Current.ReduceMotion)
            {
                if (!tintActive) Card.Background = _theme.CardBackground;
                Card.BorderBrush = _theme.CardBorder;
                return;
            }
            var (ease, ms) = GetSizeAnimationStyle(_vm.IsExpanded);
            var dur = TimeSpan.FromMilliseconds(Math.Clamp(ms * 0.34, 180, 460));
            if (!tintActive && prevBg is System.Windows.Media.Color pb && _theme.CardBackground is SolidColorBrush nb)
                AnimateSolidBrush(Card, Border.BackgroundProperty, pb, nb.Color, dur, ease);
            if (prevBd is System.Windows.Media.Color pbd && _theme.CardBorder is SolidColorBrush nbd)
                AnimateSolidBrush(Card, Border.BorderBrushProperty, pbd, nbd.Color, dur, ease);
        }
        catch
        {
            // 插值动画异常时直接应用新主题，绝不影响主流程
            if (!(_settings.Current.CoverTintBackground && _vm.IsExpanded && _vm.Artwork != null))
                Card.Background = _theme.CardBackground;
            Card.BorderBrush = _theme.CardBorder;
        }
    }

    /// <summary>把旧颜色安装到临时 brush 上并播放到新颜色的插值动画（HoldEnd 保色，对象由动画持有）。</summary>
    private void AnimateSolidBrush(DependencyObject target, DependencyProperty prop, System.Windows.Media.Color from, System.Windows.Media.Color to, TimeSpan dur, IEasingFunction ease)
    {
        var brush = new SolidColorBrush(from);
        target.SetValue(prop, brush);
        var anim = new ColorAnimation(to, dur) { EasingFunction = ease };
        anim.Completed += (_, _) =>
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = to;
        };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
    }

    private void ApplyTheme()
    {
        // 主题切换平滑过渡（1.2.1）：先记录当前卡片背景/边框颜色，供插值动画使用
        var prevBg = (Card.Background as SolidColorBrush)?.Color;
        var prevBd = (Card.BorderBrush as SolidColorBrush)?.Color;
        ApplyMenuTheme();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TextPrimary)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TextSecondary)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccentBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccentBorderBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardBackground)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardBorder)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ButtonHoverBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SliderTrackBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SliderThumbBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDaozai)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DaozaiSurfaceBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DaozaiButtonBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DaozaiButtonHoverBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DaozaiDotBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DaozaiGreenBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DaozaiRedBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DaozaiBlueBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DaozaiPurpleBrush)));
        RaisePushThemeProps();
        ApplyAppearance();
        RefreshWave();
        ApplyCoverTint(forceRebuild: true); // 主题变化时强制重建取色渐变（基色随新主题）
        AnimateThemeColors(prevBg, prevBd); // 背景/边框颜色插值过渡，深浅色切换不闪变
        ApplyExpandTintLayer();
        AnimateExpandTint(_vm.IsExpanded); // 主题/明暗切换后主题底色与不透明度同步刷新
    }

    /// <summary>展开卡片分区块的可见性随设置即时刷新。</summary>
    private void ApplyExpandedSectionVisibility()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandedShowArtTitle)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandedHeroCard)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandedShowProgress)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandedShowControls)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandedShowLyrics)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SingleLineMode)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PushShowBody)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PushShowProgress)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PushShowButtons)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PushShowInput)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MediaSessionPickerVisible)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LyricSourcePickVisible)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LyricBaseFontSize)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LyricCurrentFontSize)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LyricLineHeight)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LyricLineMargin)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LyricTranslationFontSize)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LyricsStatusFontSize)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LyricKaraokeSpeed)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandedLyricBaseBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ExpandedLyricHighlightBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CompactLyricBaseBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CompactLyricHighlightBrush)));

    }

    /// <summary>右键菜单主题色（圆角实色）。</summary>
    private void ApplyMenuTheme()
    {
        void Add(string key, Brush b) { b.Freeze(); Resources[key] = b; }
        SolidColorBrush bg, border, text, hover;
        if (_theme.IsDark)
        {
            bg = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1C, 0x1C, 0x22));
            border = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            text = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF4, 0xF5, 0xFA));
            hover = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        }
        else
        {
            bg = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xF7, 0xF8, 0xFC));
            border = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x28, 0x00, 0x00, 0x00));
            text = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1D, 0x1D, 0x24));
            hover = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x1C, 0x00, 0x00, 0x00));
        }
        Add("MenuBgBrush", bg);
        Add("MenuBorderBrush", border);
        Add("MenuTextBrush", text);
        Add("MenuHoverBrush", hover);

        // 直接设置菜单背景/前景，保证即使资源查找失败也不会出现白底
        if (IslandMenu is not null)
        {
            IslandMenu.Background = bg;
            IslandMenu.Foreground = text;
            IslandMenu.BorderBrush = border;
        }
    }
}
