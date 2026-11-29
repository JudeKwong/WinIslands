using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using WinIslands.Services;

namespace WinIslands.Mac.UI;

/// <summary>
/// macOS（Avalonia）可访问性：
/// 1) 按 <see cref="AccessibilityLabels"/> 为具名控件补 AutomationProperties.Name / HelpText；
/// 2) 未登记的交互控件从 Content / ToolTip 推导朗读名称；
/// 3) 把控件名同步为 AutomationId，方便自动化测试定位。
/// 全部带异常保护：可访问性不可用时绝不干扰正常界面。
/// </summary>
public static class Accessibility
{
    private const int MaxVisited = 4000;

    /// <summary>对整棵可视化树应用可访问性名称，返回被补充名称的控件数量。</summary>
    public static int Apply(Visual? root)
    {
        if (root is null) return 0;
        var applied = 0;
        var visited = 0;
        try { Walk(root, ref visited, ref applied); }
        catch { /* 虚拟化容器可能在遍历途中被回收 */ }
        return applied;
    }

    private static void Walk(Visual node, ref int visited, ref int applied)
    {
        if (++visited > MaxVisited) return;

        if (node is Control control) ApplyToControl(control, ref applied);

        // 延迟创建的内容（列表模板）在稍后仍需补名，这里不递归模板，只走已实例化子节点。
        foreach (var child in node.GetVisualChildren())
        {
            Walk(child, ref visited, ref applied);
        }
    }

    private static void ApplyToControl(Control control, ref int applied)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(control.Name)
                && string.IsNullOrWhiteSpace(AutomationProperties.GetAutomationId(control)))
            {
                AutomationProperties.SetAutomationId(control, control.Name);
            }

            if (AccessibilityLabels.TryGet(control.Name, out var label))
            {
                if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)))
                {
                    AutomationProperties.SetName(control, label.Name);
                    applied++;
                }
                if (!string.IsNullOrWhiteSpace(label.HelpText)
                    && string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(control)))
                {
                    AutomationProperties.SetHelpText(control, label.HelpText);
                }
                return;
            }

            if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)))
            {
                var derived = DeriveName(control);
                if (!string.IsNullOrWhiteSpace(derived))
                {
                    AutomationProperties.SetName(control, derived!.Trim());
                    applied++;
                }
            }

            if (string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(control))
                && control is Control c && c.GetValue(ToolTip.TipProperty) is string tip
                && !string.IsNullOrWhiteSpace(tip))
            {
                AutomationProperties.SetHelpText(control, tip.Trim());
            }
        }
        catch { /* 单个控件失败不影响其它控件 */ }
    }

    private static string? DeriveName(Control control) => control switch
    {
        CheckBox check when check.Content is string text && !string.IsNullOrWhiteSpace(text) => text,
        Button button when button.Content is string text && !string.IsNullOrWhiteSpace(text) => text,
        TextBox box => !string.IsNullOrWhiteSpace(box.Watermark) ? box.Watermark : null,
        ComboBox combo => combo.PlaceholderText,
        Slider slider => !string.IsNullOrWhiteSpace(slider.Name) ? slider.Name : null,
        _ => null,
    };

    /// <summary>是否为键盘可聚焦的交互控件（用于诊断与测试）。</summary>
    public static bool IsInteractive(Control control) => control switch
    {
        Button => true,   // CheckBox/ToggleButton 在 Avalonia 中也派生自 Button
        TextBox => true,
        ComboBox => true,
        Slider => true,
        ListBoxItem => true,
        NumericUpDown => true,
        _ => false,
    };
}
