using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using WinIslands.Mac.UI;

namespace WinIslands.Mac.Services;

/// <summary>
/// 菜单栏（macOS 状态栏）常驻图标：显示/隐藏灵动岛、媒体控制、设置、退出。
/// 图标为单色模板（tray.png），随菜单栏明暗自动反色。
/// 多屏模式下窗口会被重建，因此这里每次操作都通过 provider 取当前窗口。
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly TrayIcon _tray;
    private readonly Func<IReadOnlyList<Window>> _windows;
    private readonly IslandViewModel _vm;
    private bool _manuallyHidden;

    public TrayService(Application app, IslandViewModel vm, Func<IReadOnlyList<Window>> windowsProvider,
        Action openSettings, Action openLyricsEditor, Action openNotificationHistory, Action openLauncher, Action quit)
    {
        _vm = vm;
        _windows = windowsProvider;

        var menu = new NativeMenu();
        menu.Add(MakeItem("显示 / 隐藏灵动岛", ToggleIsland));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(MakeItem("播放 / 暂停", () => vm.PlayPauseCommand.Execute(null)));
        menu.Add(MakeItem("上一首", () => vm.PreviousCommand.Execute(null)));
        menu.Add(MakeItem("下一首", () => vm.NextCommand.Execute(null)));
        menu.Add(new NativeMenuItemSeparator());
        NativeMenuItem? dndItem = null;
        dndItem = MakeItem(vm.DndActive ? "勿扰：开" : "勿扰：关", () =>
        {
            vm.ToggleDndCommand.Execute(null);
            UpdateDndHeader(dndItem);
        });
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IslandViewModel.DndActive)) UpdateDndHeader(dndItem);
        };
        menu.Add(dndItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(MakeItem("逐字歌词编辑器…", openLyricsEditor));
        menu.Add(MakeItem("通知历史…", openNotificationHistory));
        menu.Add(MakeItem("快速启动器…", openLauncher));
        menu.Add(MakeItem("设置…", openSettings));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(MakeItem("退出 WinIslands", quit));

        _tray = new TrayIcon
        {
            ToolTipText = "WinIslands",
            Menu = menu,
            IsVisible = true,
        };

        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://WinIslands/Assets/tray.png"));
            _tray.Icon = new WindowIcon(stream);
        }
        catch { /* 图标加载失败不致命 */ }

        _tray.Clicked += (_, _) => ToggleIsland();
        TrayIcon.SetIcons(app, new TrayIcons { _tray });

        // 岛因「无媒体自动隐藏」而隐藏时，托盘可强制显示
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(IslandViewModel.IslandVisible)) return;
            if (_manuallyHidden || !vm.IslandVisible) return;
            foreach (var window in _windows())
            {
                if (!window.IsVisible) window.Show();
            }
        };
    }

    private void UpdateDndHeader(NativeMenuItem? item)
    {
        if (item is not null) item.Header = _vm.DndActive ? "勿扰：开" : "勿扰：关";
    }


    private static NativeMenuItem MakeItem(string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>托盘/全局快捷键共用的显示隐藏入口；手动隐藏状态由这里统一维护。</summary>
    public void ToggleIsland()
    {
        var windows = _windows();
        if (windows.Count == 0) return;
        if (windows.Any(w => w.IsVisible))
        {
            _manuallyHidden = true;
            foreach (var window in windows) window.Hide();
        }
        else
        {
            _manuallyHidden = false;
            foreach (var window in windows) window.Show();
        }
    }

    public void ShowIsland()
    {
        _manuallyHidden = false;
        foreach (var window in _windows())
        {
            if (!window.IsVisible) window.Show();
        }
    }

    public void Dispose() => _tray.Dispose();
}
