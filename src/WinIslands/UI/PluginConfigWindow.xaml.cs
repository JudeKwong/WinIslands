using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinIslands.Services;
using Color = System.Windows.Media.Color;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using MessageBox = System.Windows.MessageBox;

namespace WinIslands.UI;

/// <summary>
/// 插件设置弹窗：按 plugin.json 的 <c>settings</c> 渲染分组表单（text / textarea / number / bool / select）。
/// 没有 settings 时退回旧行为：按现有 config 推断类型、平铺一列。
/// </summary>
public partial class PluginConfigWindow : Window
{
    private readonly PluginService _plugins;
    private readonly PluginManifest _manifest;
    private readonly Action _onChanged;
    private readonly List<FieldEntry> _fields = new();

    private sealed class FieldEntry
    {
        public string Key = "";
        public string Label = "";
        public string? Description;
        public PluginFieldType Type = PluginFieldType.Text;
        public TextBox? Box;
        public CheckBox? Check;
        public ComboBox? Combo;
        public string Original = "";
    }

    public PluginConfigWindow(PluginService plugins, PluginManifest manifest, Action onChanged, ThemeService theme)
        : this(plugins, manifest, onChanged, theme.IsDark) { }

    public PluginConfigWindow(PluginService plugins, PluginManifest manifest, Action onChanged, bool dark)
    {
        _plugins = plugins;
        _manifest = manifest;
        _onChanged = onChanged;
        InitializeComponent();
        ApplyTheme(dark);
        ToolWindowBackdrop.Apply(this, GlassSurface, RootBorder, dark);

        var schema = PluginSettingsSchema.Parse(manifest.ConfigSchema);
        TitleText.Text = string.IsNullOrWhiteSpace(schema.Title) ? manifest.Name + " · 参数" : schema.Title;
        SubtitleText.Text = manifest.Id;
        BuildFields(schema, dark);

        // 与设置窗口同款圆角：把根边框按 24 圆角裁一次，毛玻璃层不会在四角露出白边。
        SizeChanged += (_, _) => UpdateClip();
        Loaded += (_, _) => UpdateClip();

        if (_fields.Count == 0)
        {
            SaveButton.Visibility = Visibility.Collapsed;
            CancelButton.Content = "关闭";
            FieldPanel.Children.Add(new TextBlock
            {
                Text = "该插件没有可配置参数。",
                FontSize = 12,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 6, 0, 0),
            });
        }
    }

    private void BuildFields(PluginSettingsSchema schema, bool dark)
    {
        if (!schema.IsEmpty)
        {
            foreach (var group in schema.Groups)
            {
                if (group.Fields.Count == 0) continue;
                if (!string.IsNullOrWhiteSpace(group.Title))
                {
                    FieldPanel.Children.Add(new TextBlock
                    {
                        Text = group.Title,
                        FontSize = 12.5,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, _fields.Count == 0 ? 2 : 14, 0, 2),
                        Foreground = FindResource("TextPrimaryBrush") as Brush ?? Brushes.Black,
                    });
                }
                if (!string.IsNullOrWhiteSpace(group.Description))
                {
                    FieldPanel.Children.Add(new TextBlock
                    {
                        Text = group.Description,
                        FontSize = 10.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 6),
                        Foreground = FindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray,
                    });
                }
                foreach (var field in group.Fields)
                {
                    AddField(field.Key, field.Title, field.Description, field.Type,
                        field.Default, field.Placeholder, field.Min, field.Max, field.Step, field.Options);
                }
            }
            return;
        }

        // 没有 settings：沿用旧逻辑，按已有 config 键平铺，类型靠值推断。
        foreach (var key in _manifest.Config.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var value = _manifest.Config.TryGetValue(key, out var v) ? v ?? "" : "";
            AddField(key, key, null, InferType(value), "", "", null, null, null, Array.Empty<PluginSettingOption>());
        }
    }

    private void AddField(string key, string label, string? description, PluginFieldType type,
        string defaultValue, string placeholder, double? min, double? max, double? step,
        IReadOnlyList<PluginSettingOption> options)
    {
        var original = _manifest.Config.TryGetValue(key, out var current) ? current ?? "" : defaultValue;
        var entry = new FieldEntry
        {
            Key = key,
            Label = string.IsNullOrWhiteSpace(label) ? key : label,
            Description = description,
            Type = type,
            Original = original,
        };
        _fields.Add(entry);
        FieldPanel.Children.Add(CreateFieldRow(entry, placeholder, min, max, step, options));
    }

    private static PluginFieldType InferType(string value)
    {
        var t = value.Trim();
        if (t.Equals("on", StringComparison.OrdinalIgnoreCase) || t.Equals("off", StringComparison.OrdinalIgnoreCase)
            || t.Equals("true", StringComparison.OrdinalIgnoreCase) || t.Equals("false", StringComparison.OrdinalIgnoreCase))
            return PluginFieldType.Bool;
        if (long.TryParse(t, out _) || double.TryParse(t, out _)) return PluginFieldType.Number;
        return PluginFieldType.Text;
    }

    private UIElement CreateFieldRow(FieldEntry entry, string placeholder, double? min, double? max, double? step,
        IReadOnlyList<PluginSettingOption> options)
    {
        var textColor = FindResource("TextPrimaryBrush") as Brush ?? Brushes.Black;
        var secondary = FindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray;
        var controlBg = FindResource("ControlBgBrush") as Brush;
        var controlBorder = FindResource("ControlBorderBrush") as Brush;
        var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };

        if (entry.Type == PluginFieldType.Bool)
        {
            var check = new CheckBox
            {
                IsChecked = !IsOffValue(entry.Original),
                Foreground = textColor,
                FontSize = 12,
                Content = entry.Label,
                VerticalAlignment = VerticalAlignment.Center,
            };
            entry.Check = check;
            row.Children.Add(check);
        }
        else
        {
            row.Children.Add(new TextBlock
            {
                Text = entry.Label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = textColor,
                Margin = new Thickness(0, 0, 0, 4),
            });

            if (entry.Type == PluginFieldType.Select)
            {
                var combo = new ComboBox
                {
                    FontSize = 12,
                    MinHeight = 28,
                    ItemsSource = options,
                    DisplayMemberPath = nameof(PluginSettingOption.Label),
                    SelectedValuePath = nameof(PluginSettingOption.Value),
                    Background = controlBg,
                    BorderBrush = controlBorder,
                    Foreground = textColor,
                };
                combo.SelectedValue = options.Any(o => string.Equals(o.Value, entry.Original, StringComparison.OrdinalIgnoreCase))
                    ? entry.Original
                    : options.FirstOrDefault()?.Value ?? "";
                if (combo.SelectedIndex < 0 && options.Count > 0) combo.SelectedIndex = 0;
                entry.Combo = combo;
                row.Children.Add(combo);
            }
            else
            {
                var box = new TextBox
                {
                    Text = entry.Original,
                    FontSize = 12,
                    Padding = new Thickness(8, 6, 8, 6),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Foreground = textColor,
                    Background = controlBg,
                    BorderBrush = controlBorder,
                    BorderThickness = new Thickness(1),
                    AcceptsReturn = entry.Type == PluginFieldType.TextArea,
                    TextWrapping = entry.Type == PluginFieldType.TextArea ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    Height = entry.Type == PluginFieldType.TextArea ? 72 : double.NaN,
                    VerticalScrollBarVisibility = entry.Type == PluginFieldType.TextArea
                        ? ScrollBarVisibility.Auto
                        : ScrollBarVisibility.Disabled,
                };
                if (!string.IsNullOrWhiteSpace(placeholder)) box.ToolTip = placeholder;
                entry.Box = box;
                row.Children.Add(box);
            }
        }

        var hint = entry.Description ?? "";
        if (entry.Type == PluginFieldType.Number)
        {
            var range = new PluginSettingField
            {
                Min = min,
                Max = max,
                Step = step,
            }.RangeHint();
            if (!string.IsNullOrEmpty(range))
                hint = string.IsNullOrWhiteSpace(hint) ? range : hint + " · " + range;
        }

        if (!string.IsNullOrWhiteSpace(hint))
        {
            row.Children.Add(new TextBlock
            {
                Text = hint,
                FontSize = 10,
                Foreground = secondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(entry.Type == PluginFieldType.Bool ? 24 : 0, 3, 0, 0),
            });
        }
        return row;
    }

    private static bool IsOffValue(string value)
    {
        var t = value.Trim();
        return t.Equals("off", StringComparison.OrdinalIgnoreCase)
            || t.Equals("false", StringComparison.OrdinalIgnoreCase)
            || t.Equals("0", StringComparison.OrdinalIgnoreCase)
            || t.Length == 0;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var config = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in _fields)
        {
            if (field.Check is not null)
                config[field.Key] = field.Check.IsChecked == true ? "on" : "off";
            else if (field.Combo is not null)
                config[field.Key] = Convert.ToString(field.Combo.SelectedValue) ?? "";
            else
                config[field.Key] = field.Box?.Text?.Trim() ?? "";
        }
        if (_plugins.SetConfig(_manifest.Id, config))
        {
            _onChanged();
            Close();
        }
        else
        {
            MessageBox.Show(this, "参数保存失败，请检查插件目录写入权限。", "WinIslands", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ApplyTheme(bool dark)
    {
        var bg = new SolidColorBrush(dark ? Color.FromRgb(0x16, 0x17, 0x1E) : Color.FromRgb(0xF6, 0xF6, 0xFA));
        bg.Freeze();
        var border = new SolidColorBrush(dark
            ? Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x66, 0x00, 0x00, 0x00));
        var text = new SolidColorBrush(dark ? Color.FromRgb(0xF2, 0xF2, 0xF7) : Color.FromRgb(0x1D, 0x1D, 0x24));
        var secondary = new SolidColorBrush(dark ? Color.FromRgb(0xB8, 0xB8, 0xC8) : Color.FromRgb(0x5B, 0x5B, 0x68));
        var control = new SolidColorBrush(dark ? Color.FromArgb(0x35, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x18, 0x00, 0x00, 0x00));
        var controlBorder = new SolidColorBrush(dark ? Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x30, 0x00, 0x00, 0x00));
        var surface = new SolidColorBrush(dark ? Color.FromRgb(0x16, 0x17, 0x1E) : Color.FromRgb(0xF6, 0xF6, 0xFA));
        surface.Freeze();
        RootBorder.Background = surface;
        RootBorder.BorderBrush = border;
        RootBorder.BorderThickness = new Thickness(1);
        GlassSurface.TintBrush = bg;
        GlassSurface.IsDark = dark;
        RootBorder.BorderBrush = border;
        Foreground = text;
        Resources["TextPrimaryBrush"] = text;
        Resources["TextSecondaryBrush"] = secondary;
        Resources["ControlBgBrush"] = control;
        Resources["ControlBorderBrush"] = controlBorder;
        // 已有控件动态资源会跟随；手动创建的控件在 BuildFields 时取资源，需重建一次
        foreach (var entry in _fields)
        {
            if (entry.Check is not null) entry.Check.Foreground = text;
            if (entry.Box is not null)
            {
                entry.Box.Foreground = text;
                entry.Box.Background = control;
                entry.Box.BorderBrush = controlBorder;
            }
            if (entry.Combo is not null)
            {
                entry.Combo.Foreground = text;
                entry.Combo.Background = control;
                entry.Combo.BorderBrush = controlBorder;
            }
        }
    }

    private void UpdateClip()
    {
        if (RootBorder.ActualWidth <= 0 || RootBorder.ActualHeight <= 0) return;
        RootBorder.Clip = new RectangleGeometry(
            new Rect(0, 0, RootBorder.ActualWidth, RootBorder.ActualHeight), 24, 24);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
