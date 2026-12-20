using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WinIslands.Glass;
using WinIslands.Services;
using WinIslands.UI.Converters;
using Xunit;

namespace WinIslands.Tests;

/// <summary>
/// 设置页「液态玻璃：关闭 / 通透 / 磨砂 / 自定义」单选组的绑定回归。
/// 直接测转换器，并在 STA 线程真的建一组 RadioButton 走一遍 TwoWay 绑定，
/// 防止出现「点了关闭但设置没写回」这种只有上手才会发现的问题。
/// </summary>
public sealed class GlassModeBindingTests
{
    [Theory]
    [InlineData("Off", "Off", true)]
    [InlineData("Off", "off", true)]
    [InlineData("Liquid", "Off", false)]
    [InlineData(null, "Off", false)]
    public void Converter_ConvertComparesOptionValue(string? current, string option, bool expected)
        => Assert.Equal(expected, new OptionEqualsConverter().Convert(current, typeof(bool), option, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void Converter_ConvertBackOnlyWritesWhenChecked()
    {
        var converter = new OptionEqualsConverter();
        Assert.Equal("Frosted", converter.ConvertBack(true, typeof(string), "Frosted", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Same(Binding.DoNothing, converter.ConvertBack(false, typeof(string), "Frosted", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void RadioGroup_RoundTripsModeInBothDirections()
    {
        RunOnSta(() =>
        {
            var vm = new GlassModeVm { Mode = GlassMode.Frosted };
            var (off, liquid, frosted) = BuildGroup(vm);

            // 设置 → 界面：磨砂被选中，其余未选
            Assert.False(off.IsChecked);
            Assert.False(liquid.IsChecked);
            Assert.True(frosted.IsChecked);

            // 界面 → 设置：点「关闭」把模式写回 Off，并取消其余单选项
            off.IsChecked = true;
            Assert.Equal(GlassMode.Off, vm.Mode);
            Assert.False(frosted.IsChecked);

            // 再切回「通透」
            liquid.IsChecked = true;
            Assert.Equal(GlassMode.LiquidPreset, vm.Mode);
            Assert.False(off.IsChecked);
        });
    }

    [Fact]
    public void AppSettings_DefaultIsLiquidAndOffRoundTripsThroughPresetLookup()
    {
        // 关闭时图层不启用，但仍应有一份可用材质（避免空引用）
        var settings = new AppSettings { LiquidGlassMode = GlassMode.Off };
        Assert.False(GlassMode.IsEnabled(settings.LiquidGlassMode));
        Assert.Equal("Liquid", GlassMaterial.ForPreset(GlassMode.Normalize(settings.LiquidGlassMode)).Preset);
    }

    private static (RadioButton off, RadioButton liquid, RadioButton frosted) BuildGroup(GlassModeVm vm)
    {
        var converter = new OptionEqualsConverter();
        RadioButton Make(string option)
        {
            var rb = new RadioButton { GroupName = "GlassMode" };
            rb.SetBinding(ToggleButton_IsCheckedProperty, new Binding(nameof(GlassModeVm.Mode))
            {
                Source = vm,
                Mode = BindingMode.TwoWay,
                Converter = converter,
                ConverterParameter = option,
            });
            return rb;
        }

        var off = Make(GlassMode.Off);
        var liquid = Make(GlassMode.LiquidPreset);
        var frosted = Make(GlassMode.Frosted);

        // 需要有父容器，RadioButton 的分组互斥才会生效
        var panel = new StackPanel();
        panel.Children.Add(off);
        panel.Children.Add(liquid);
        panel.Children.Add(frosted);
        return (off, liquid, frosted);
    }

    private static readonly DependencyProperty ToggleButton_IsCheckedProperty =
        System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty;

    private sealed class GlassModeVm : INotifyPropertyChanged
    {
        private string _mode = GlassMode.LiquidPreset;

        public string Mode
        {
            get => _mode;
            set
            {
                if (_mode == value) return;
                _mode = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Mode)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (Application.Current is null) _ = new Application();
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new AggregateException(failure);
    }
}