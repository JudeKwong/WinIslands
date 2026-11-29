using System.Diagnostics;
using WinIslands.Services;

namespace WinIslands.Mac.Services;

/// <summary>
/// macOS 系统通知（macOS 11+）：使用系统自带的 osascript display notification，
/// 不依赖 macOS 12+ 的 UserNotifications API，也不引入额外原生依赖。
/// 通知权限由系统“通知”设置控制；失败只记日志，不影响上岛卡片显示。
/// </summary>
public sealed class MacSystemNotificationService
{
    private const string Script =
        "on run argv\n" +
        "set theTitle to item 1 of argv\n" +
        "set theSubtitle to item 2 of argv\n" +
        "set theBody to item 3 of argv\n" +
        "if theSubtitle is \"\" then\n" +
        "display notification theBody with title theTitle\n" +
        "else\n" +
        "display notification theBody with title theTitle subtitle theSubtitle\n" +
        "end if\n" +
        "end run";

    private readonly SettingsService _settings;
    private int _warned;

    public MacSystemNotificationService(SettingsService settings) => _settings = settings;

    public void Notify(IslandPush push, bool dndActive)
    {
        if (!ShouldSend(_settings.Current, dndActive, push)) return;
        if (!OperatingSystem.IsMacOS()) return;

        try
        {
            var body = string.IsNullOrWhiteSpace(push.Body) ? push.Title : push.Body;
            var psi = new ProcessStartInfo("/usr/bin/osascript")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(Script);
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(push.Title);
            psi.ArgumentList.Add(push.Subtitle ?? "");
            psi.ArgumentList.Add(body);
            using var process = Process.Start(psi);
            process?.StandardError.Dispose();
            process?.StandardOutput.Dispose();
        }
        catch (Exception ex)
        {
            if (Interlocked.Exchange(ref _warned, 1) == 0)
                AppLogger.Warn($"macOS system notification failed: {ex.Message}");
        }
    }

    internal static bool ShouldSend(AppSettings settings, bool dndActive, IslandPush? push)
        => settings.MacSystemNotificationsEnabled
           && !dndActive
           && push is not null
           && !string.IsNullOrWhiteSpace(push.Title);
}
