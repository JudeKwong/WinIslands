using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using WinIslands.Services;

namespace WinIslands.UI;

/// <summary>页面设置窗口里的一行：绑定到设置视图模型的 Working.* 属性。</summary>
public sealed record PageSettingField(string Label, string BindingPath, bool IsBool, string? Hint = null);

/// <summary>
/// 页面卡片的独立设置窗口（音乐、天气等）。与主设置窗口同一套圆角/配色：
/// 分层窗口 + 24 圆角 + 主题底色，字段直接双向绑定到 SettingsViewModel.Working。
/// </summary>
public partial class PageSettingsWindow : Window
{
    private readonly SettingsViewModel _vm;
    private readonly Action _onSaved;

    public PageSettingsWindow(SettingsViewModel vm, string title, IReadOnlyList<PageSettingField> fields, Action onSaved)
    {
        _vm = vm;
        _onSaved = onSaved;
        InitializeComponent();
        DataContext = vm;
        TitleText.Text = title;
        SubtitleText.Text = "更改会立即保存";
        ApplyTheme(IsSystemDark());
        BuildFields(fields);
        SizeChanged += (_, _) => UpdateClip();
        Loaded += (_, _) => UpdateClip();
    }

    private void UpdateClip()
    {
        if (RootBorder.ActualWidth <= 0 || RootBorder.ActualHeight <= 0) return;
        RootBorder.Clip = new RectangleGeometry(
            new Rect(0, 0, RootBorder.ActualWidth, RootBorder.ActualHeight), 24, 24);
    }

    private void BuildFields(IReadOnlyList<PageSettingField> fields)
    {
        var textColor = (Brush)Resources["TextPrimaryBrush"];
        var secondary = (Brush)Resources["TextSecondaryBrush"];
        var controlBg = (Brush)Resources["ControlBgBrush"];
        var controlBorder = (Brush)Resources["ControlBorderBrush"];

        foreach (var field in fields)
        {
            if (field.IsBool)
            {
                var check = new CheckBox
                {
                    Content = field.Label,
                    FontSize = 12,
                    Foreground = textColor,
                    Margin = new Thickness(0, 0, 0, 8),
                };
                check.SetBinding(ToggleButton.IsCheckedProperty, new Binding(field.BindingPath)
                {
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
                });
                FieldPanel.Children.Add(check);
            }
            else
            {
                FieldPanel.Children.Add(new TextBlock
                {
                    Text = field.Label,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = textColor,
                    Margin = new Thickness(0, 4, 0, 4),
                });
                var box = new TextBox
                {
                    Text = string.Empty,
                    FontSize = 12,
                    Padding = new Thickness(8, 6, 8, 6),
                    Foreground = textColor,
                    Background = controlBg,
                    BorderBrush = controlBorder,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 0, 6),
                };
                box.SetBinding(TextBox.TextProperty, new Binding(field.BindingPath)
                {
                    Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
                });
                FieldPanel.Children.Add(box);
            }

            if (!string.IsNullOrWhiteSpace(field.Hint))
            {
                FieldPanel.Children.Add(new TextBlock
                {
                    Text = field.Hint,
                    FontSize = 10,
                    Foreground = secondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 10),
                });
            }
        }
    }

    private void ApplyTheme(bool dark)
    {
        var bg = new SolidColorBrush(dark ? Color.FromRgb(0x16, 0x17, 0x1E) : Color.FromRgb(0xF6, 0xF6, 0xFA));
        var border = new SolidColorBrush(dark
            ? Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x33, 0x00, 0x00, 0x00));
        var text = new SolidColorBrush(dark ? Color.FromRgb(0xF2, 0xF2, 0xF7) : Color.FromRgb(0x1D, 0x1D, 0x24));
        var secondary = new SolidColorBrush(dark ? Color.FromRgb(0xB8, 0xB8, 0xC8) : Color.FromRgb(0x5B, 0x5B, 0x68));
        var control = new SolidColorBrush(dark ? Color.FromArgb(0x35, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x18, 0x00, 0x00, 0x00));
        var controlBorder = new SolidColorBrush(dark ? Color.FromArgb(0x45, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x30, 0x00, 0x00, 0x00));

        bg.Freeze(); border.Freeze(); text.Freeze(); secondary.Freeze(); control.Freeze(); controlBorder.Freeze();
        RootBorder.Background = bg;
        RootBorder.BorderBrush = border;
        Foreground = text;
        Resources["TextPrimaryBrush"] = text;
        Resources["TextSecondaryBrush"] = secondary;
        Resources["ControlBgBrush"] = control;
        Resources["ControlBorderBrush"] = controlBorder;
    }

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch { return false; }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _onSaved();
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}