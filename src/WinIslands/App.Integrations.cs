using System;
using System.Windows.Threading;
using WinIslands.Services;
using WinIslands.UI;

namespace WinIslands;

public partial class App
{
    private IntegrationsService? _integrations;

    private void ConfigureIslandApi(IslandApiServer api)
    {
        api.StatusProvider = () => Dispatcher.Invoke(BuildRuntimeStatus, DispatcherPriority.Background);
        api.ActionRequested += action => Dispatcher.BeginInvoke(
            new Action(() => HandleIslandApiAction(action)), DispatcherPriority.Normal);
    }

    private IslandRuntimeStatus BuildRuntimeStatus()
    {
        if (_vm is null)
            return new IslandRuntimeStatus { ActivePushes = _islandApi?.ActivePushes.Count ?? 0 };

        return new IslandRuntimeStatus
        {
            Visible = _vm.IsVisible,
            Page = _vm.ActivePageTitle,
            HasMedia = _vm.HasMedia,
            Title = _vm.Title,
            Artist = _vm.Artist,
            Playing = _vm.IsPlaying,
            DoNotDisturb = _settings is not null && DoNotDisturb.IsActive(_settings.Current),
            ActivePushes = _islandApi?.ActivePushes.Count ?? 0,
            UpdatedAt = DateTime.Now,
        };
    }

    private void HandleIslandApiAction(string action)
    {
        switch (action.Trim().ToLowerInvariant())
        {
            case "toggle-dnd":
                if (_settings is null) return;
                var on = !DoNotDisturb.IsActive(_settings.Current);
                _settings.Update(s => s.DoNotDisturbManual = on);
                _tray?.SetDoNotDisturbChecked(on);
                break;
            case "toggle-visible":
                _vm?.ToggleUserVisible();
                break;
            case "next-page":
                _vm?.NextPageCommand.Execute(null);
                break;
            case "prev-page":
                _vm?.PrevPageCommand.Execute(null);
                break;
            case "open-settings":
                OpenSettings();
                break;
            case "open-lyrics":
                ToggleLyricsWindow();
                break;
            case "test-notification":
                _vm?.ShowEventCard("api:test", "WinIslands", "Island API connected", "\uE7F4", "success", 5);
                break;
            default:
                AppLogger.Warn($"Island API ignored unknown action: {action}");
                break;
        }
    }
}
