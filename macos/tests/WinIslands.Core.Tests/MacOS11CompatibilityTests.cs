using WinIslands.Services;

namespace WinIslands.Tests;

/// <summary>
/// Guards the macOS 11 (Big Sur) compatibility contract. The legacy net7.0 /
/// Avalonia 11 channel must keep building, packaging and publishing next to the
/// modern net10.0 / Avalonia 12 channel; losing any piece would silently drop
/// Big Sur users on the next release.
/// </summary>
public sealed class MacOS11CompatibilityTests
{
    private static readonly string MacRoot = FindMacRoot();
    private static readonly string RepoRoot = Path.GetFullPath(Path.Combine(MacRoot, ".."));

    private static string FindMacRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WinIslands.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException(
            "Could not locate macos/WinIslands.sln above " + AppContext.BaseDirectory);
    }

    private static string ReadMac(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { MacRoot }.Concat(parts).ToArray()));

    private static string ReadRepo(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { RepoRoot }.Concat(parts).ToArray()));

    private static string ItemGroupFor(string csproj, string targetFramework)
    {
        var marker = "<ItemGroup Condition=\"'$(TargetFramework)' == '" + targetFramework + "'\">";
        var start = csproj.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"No ItemGroup for {targetFramework} found");
        var end = csproj.IndexOf("</ItemGroup>", start, StringComparison.Ordinal);
        Assert.True(end > start, $"Unterminated ItemGroup for {targetFramework}");
        return csproj[(start + marker.Length)..end];
    }

    [Fact]
    public void MacApp_TargetsModernAndMacOS11Runtimes()
    {
        var csproj = ReadMac("src", "WinIslands.Mac", "WinIslands.Mac.csproj");

        Assert.Contains("<TargetFrameworks>net10.0;net7.0</TargetFrameworks>", csproj);
        Assert.Contains("<CheckEolTargetFramework>false</CheckEolTargetFramework>", csproj);
        Assert.DoesNotContain("<TargetFrameworks>net10.0</TargetFrameworks>", csproj);
    }

    [Fact]
    public void MacOS11Channel_PinsAvalonia11NativeBackendWithoutDesktopPackage()
    {
        var csproj = ReadMac("src", "WinIslands.Mac", "WinIslands.Mac.csproj");
        var legacy = ItemGroupFor(csproj, "net7.0");

        Assert.Matches(@"Avalonia"" Version=""11\.[0-9.]+""", legacy);
        Assert.Contains("Avalonia.Native", legacy);
        Assert.Contains("Avalonia.Skia", legacy);
        // Avalonia.Desktop drags in the Linux/FreeDesktop graph and is unnecessary
        // (and untested) for the macOS 11 bundle.
        Assert.DoesNotContain("Include=\"Avalonia.Desktop\"", legacy);
    }

    [Fact]
    public void ModernChannel_StaysOnAvalonia12()
    {
        var csproj = ReadMac("src", "WinIslands.Mac", "WinIslands.Mac.csproj");
        var modern = ItemGroupFor(csproj, "net10.0");

        Assert.Matches(@"Avalonia"" Version=""12\.[0-9.]+""", modern);
        Assert.Contains("Avalonia.Desktop", modern);
    }

    [Fact]
    public void LegacyBuild_UsesNativeBackendInsteadOfPlatformDetect()
    {
        var program = ReadMac("src", "WinIslands.Mac", "Program.cs");

        Assert.Contains("#if NET7_0", program);
        Assert.Contains(".UseAvaloniaNative()", program);
        Assert.Contains(".UseSkia()", program);
        Assert.Contains(".UsePlatformDetect()", program);
    }

    [Fact]
    public void LegacyUi_FallsBackToAvalonia11WindowAndTextBoxApis()
    {
        var window = ReadMac("src", "WinIslands.Mac", "Views", "IslandWindow.axaml.cs");

        Assert.Contains("#if NET8_0_OR_GREATER", window);
        Assert.Contains("WindowDecorations.None", window);
        Assert.Contains("SystemDecorations.None", window);
        Assert.Contains("TextBox.PlaceholderTextProperty", window);
        Assert.Contains("TextBox.WatermarkProperty", window);
    }

    [Fact]
    public void PackageScript_DeclaresMacOS11MinimumAndVerifiesEveryMachO()
    {
        var script = ReadMac("tools", "package_mac.py");

        Assert.Contains("MIN_MACOS = '11.0'", script);
        Assert.Contains("verify_application(app, MIN_MACOS)", script);
        Assert.Contains("-for-MacOS-Apple-Silicon.dmg", script);
        Assert.Contains("-for-MacOS-Intel.dmg", script);
        Assert.Contains("<key>LSMinimumSystemVersion</key>", script);
        Assert.True(File.Exists(Path.Combine(MacRoot, "tools", "check_min_macos.py")));
    }

    [Fact]
    public void MachOChecker_ReadsBuildVersionAndRejectsNewerMinimums()
    {
        var checker = ReadMac("tools", "check_min_macos.py");

        Assert.Contains("LC_BUILD_VERSION = 0x32", checker);
        Assert.Contains("LC_VERSION_MIN_MACOSX = 0x24", checker);
        Assert.Contains("platform == 1", checker);
        Assert.Contains("if version > limit", checker);
    }

    [Fact]
    public void ReleaseWorkflow_BuildsPerChipMacOSPackages()
    {
        var workflow = ReadRepo(".github", "workflows", "release.yml");

        Assert.Contains("-f net7.0", workflow);
        Assert.Contains("package_mac.py", workflow);
        Assert.Contains("-for-MacOS-Apple-Silicon.dmg", workflow);
        Assert.Contains("-for-MacOS-Intel.dmg", workflow);
        Assert.Contains("-for-Windows.exe", workflow);
        Assert.DoesNotContain("-for-MacOS.dmg", workflow);
        Assert.DoesNotContain("--flavor", workflow);
        Assert.DoesNotContain("macos11-x64.zip", workflow);
        Assert.DoesNotContain("macos11-arm64.zip", workflow);
        Assert.DoesNotContain("macos11-signatures.json", workflow);

        var assetsStart = workflow.IndexOf("assets=(", StringComparison.Ordinal);
        Assert.True(assetsStart >= 0);
        var assetsEnd = workflow.IndexOf(")", assetsStart, StringComparison.Ordinal);
        var publishedAssets = workflow[assetsStart..assetsEnd];
        Assert.DoesNotContain("-signatures.json", publishedAssets);
        Assert.DoesNotContain("macos-signatures.json", publishedAssets);
    }

    [Fact]
    public void Docs_KeepMacOS11ContractVisible()
    {
        var contributing = ReadRepo("CONTRIBUTING.md");
        Assert.Contains("macOS 11", contributing);
        Assert.Contains("net7.0", contributing);
        Assert.DoesNotContain("macOS 13+", contributing);

        var readme = ReadRepo("README.md");
        Assert.Contains("macOS 11", readme);
        Assert.Contains("-for-MacOS-Apple-Silicon.dmg", readme);
        Assert.Contains("-for-MacOS-Intel.dmg", readme);
        Assert.DoesNotContain("macos11-x64.zip", readme);
        Assert.DoesNotContain("macos11-arm64.zip", readme);
    }

    [Fact]
    public void AgentsFile_RecordsMacOS11AsLongTermRule()
    {
        var agents = ReadRepo("AGENTS.md");
        Assert.Contains("macOS 11", agents);
        Assert.Contains("长期规则", agents);
    }
    [Fact]
    public void FeatureMatrix_TracksWindowsAndMacParity()
    {
        var doc = ReadRepo("docs", "FEATURE_PARITY.md");

        Assert.Contains("macOS 11", doc);
        Assert.Contains("上岛", doc);
        Assert.Contains("插件市场", doc);
        Assert.Contains("推送卡片", doc);
        Assert.Contains("天气", doc);
    }
    [Fact]
    public void Website_TellsUsersWhichPackageRunsOnMacOS11()
    {
        var html = ReadRepo("website", "index.html");

        Assert.Contains("-for-MacOS-Apple-Silicon.dmg", html);
        Assert.Contains("-for-MacOS-Intel.dmg", html);
        Assert.Contains("-for-Windows.exe", html);
        Assert.Contains("macOS 11", html);
        Assert.DoesNotContain("macos11-arm64.zip", html);
        Assert.DoesNotContain("macos11-x64.zip", html);
        // Download buttons must keep routing to the Releases page, not direct assets.
        Assert.DoesNotContain(".dmg\"", html);
        Assert.DoesNotContain(".zip\"", html);
    }

    [Fact]
    public void MacOSPluginSample_UsesShellEntryWithMatchingHash()
    {
        var sampleDir = Path.Combine(RepoRoot, "docs", "sdk-examples", "plugin-hello-world-macos");
        var manifestPath = Path.Combine(sampleDir, "plugin.json");
        Assert.True(File.Exists(manifestPath), "macOS plugin sample manifest is missing");

        var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath)).RootElement;
        var entry = manifest.GetProperty("entry").GetString();
        Assert.Equal("run.sh", entry);
        Assert.True(PluginService.IsSupportedEntry(Path.Combine(sampleDir, entry!), PluginService.PluginHostPlatform.MacOS, null));

        var entryPath = Path.Combine(sampleDir, entry!);
        Assert.True(File.Exists(entryPath));
        var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(entryPath)));
        Assert.Equal(manifest.GetProperty("sha256").GetString(), actual);
    }

    [Fact]
    public void MacSystemStatus_UsesMacOS11SafeNativeSampling()
    {
        var source = ReadMac("src", "WinIslands.Core", "Services", "MacSystemStatusService.cs");

        // Mach host_statistics / getifaddrs / sysctlbyname / pmset / ioreg all exist on Big Sur.
        Assert.Contains("host_statistics", source, StringComparison.Ordinal);
        Assert.Contains("host_statistics64", source, StringComparison.Ordinal);
        Assert.Contains("getifaddrs", source, StringComparison.Ordinal);
        Assert.Contains("OperatingSystem.IsMacOS()", source, StringComparison.Ordinal);
        Assert.Contains("pmset", source, StringComparison.Ordinal);
        Assert.Contains("ioreg", source, StringComparison.Ordinal);
        // Never shell out to privileged / newer-only sampling helpers.
        Assert.DoesNotContain("powermetrics", source, StringComparison.Ordinal);
        Assert.DoesNotContain("IOReport", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SMCReadKey", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SystemStatusChips_AreWiredIntoCompactAndExpandedIsland()
    {
        var island = ReadMac("src", "WinIslands.Mac", "Views", "IslandWindow.axaml");
        Assert.Contains("CompactSystemChips", island, StringComparison.Ordinal);
        Assert.Contains("ExpandedSystemChips", island, StringComparison.Ordinal);
        Assert.Contains("ShowCompactSystemChips", island, StringComparison.Ordinal);
        Assert.Contains("ShowExpandedSystemChips", island, StringComparison.Ordinal);

        var code = ReadMac("src", "WinIslands.Mac", "Views", "IslandWindow.axaml.cs");
        Assert.Contains("ShowExpandedSystemChips", code, StringComparison.Ordinal);
        Assert.Contains("ExpandedSystemChips.Count", code, StringComparison.Ordinal);
    }

    [Fact]
    public void PluginComponents_RenderInCompactAndExpandedIsland()
    {
        var island = ReadMac("src", "WinIslands.Mac", "Views", "IslandWindow.axaml");
        Assert.Contains("CompactPluginChips", island, StringComparison.Ordinal);
        Assert.Contains("ShowCompactPluginChips", island, StringComparison.Ordinal);
        Assert.Contains("PluginChips", island, StringComparison.Ordinal);

        var vm = ReadMac("src", "WinIslands.Mac", "UI", "IslandViewModel.cs");
        Assert.Contains("_compactPluginChipsView", vm, StringComparison.Ordinal);
        Assert.Contains("ShowWhenIdle", vm, StringComparison.Ordinal);
        Assert.Contains("ShowWhenPlaying", vm, StringComparison.Ordinal);
        Assert.Contains(".OrderBy(x => x.Order)", vm, StringComparison.Ordinal);
        // Compact date/weather yield to plugin or system chips instead of overlapping them.
        Assert.Contains("!ShowCompactPluginChips", vm, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsPage_ExposesSystemStatusTogglesForBothCadences()
    {
        var xaml = ReadMac("src", "WinIslands.Mac", "Views", "SettingsWindow.axaml");
        foreach (var name in new[]
                 {
                     "CpuIdleBox", "CpuPlayingBox", "RamIdleBox", "RamPlayingBox",
                     "GpuIdleBox", "GpuPlayingBox", "NetIdleBox", "NetPlayingBox",
                     "DiskIdleBox", "DiskPlayingBox", "BatteryIdleBox", "BatteryPlayingBox",
                 })
        {
            Assert.Contains("Name=\"" + name + "\"", xaml, StringComparison.Ordinal);
        }

        var code = ReadMac("src", "WinIslands.Mac", "Views", "SettingsWindow.axaml.cs");
        Assert.Contains("Components.CpuWhenIdle", code, StringComparison.Ordinal);
        Assert.Contains("Components.BatteryWhenPlaying", code, StringComparison.Ordinal);
    }

    [Fact]
    public void PluginDocs_DescribePlatformSpecificEntries()
    {
        var development = ReadRepo("docs", "PLUGIN_DEVELOPMENT.md");
        Assert.Contains("interpreter", development);
        Assert.Contains(".command", development);
        Assert.Contains("WINISLANDS_PLUGIN_OS", development);
        Assert.Contains("macOS", development);
    }

    [Fact]
    public void QuickLauncher_SupportsClipboardSearchAndWindowSwitchingOnMacOS11()
    {
        var launcher = ReadMac("src", "WinIslands.Mac", "Views", "QuickLauncherWindow.axaml.cs");
        Assert.Contains("RowKind.ClipboardText", launcher, StringComparison.Ordinal);
        Assert.Contains("RowKind.SwitchWindow", launcher, StringComparison.Ordinal);
        Assert.Contains("MacWindowSwitchService.ListAsync", launcher, StringComparison.Ordinal);
        Assert.Contains("MacWindowSwitchService.ActivateAsync", launcher, StringComparison.Ordinal);
        Assert.Contains("EnsureClipboard", launcher, StringComparison.Ordinal);
        Assert.Contains("TryGetTextAsync", launcher, StringComparison.Ordinal);

        var service = ReadMac("src", "WinIslands.Mac", "Services", "MacWindowSwitchService.cs");
        Assert.Contains("\"/usr/bin/osascript\"", service, StringComparison.Ordinal);
        Assert.Contains("lsappinfo", service, StringComparison.Ordinal);
        Assert.Contains("OperatingSystem.IsMacOS()", service, StringComparison.Ordinal);
        Assert.Contains("WaitForExitAsync", service, StringComparison.Ordinal);
        // 子进程必须异步等待，不能阻塞 UI 线程。
        Assert.DoesNotContain(".WaitForExit()", service, StringComparison.Ordinal);
        // macOS 12+ 专属 API 不得出现在 macOS 构建。
        foreach (var banned in new[] { "ScreenCaptureKit", "SMAppService", "SCShareableContent", "NSWorkspace.OpenConfiguration" })
            Assert.DoesNotContain(banned, service, StringComparison.Ordinal);

        var settings = ReadMac("src", "WinIslands.Core", "Services", "AppSettings.cs");
        foreach (var prop in new[]
                 {
                     "LauncherCalculatorEnabled", "LauncherUnitConvertEnabled",
                     "LauncherClipboardEnabled", "LauncherWindowSwitchEnabled",
                 })
            Assert.Contains(prop, settings, StringComparison.Ordinal);

        var settingsXaml = ReadMac("src", "WinIslands.Mac", "Views", "SettingsWindow.axaml");
        Assert.Contains("LauncherClipboardBox", settingsXaml, StringComparison.Ordinal);
        Assert.Contains("LauncherWindowSwitchBox", settingsXaml, StringComparison.Ordinal);

        var docs = ReadRepo("docs", "FEATURE_PARITY.md");
        Assert.Contains("窗口/应用切换", docs, StringComparison.Ordinal);
    }

    [Fact]
    public void IslandHotPaths_AvoidBlockingIoOnUiThread()
    {
        var vm = ReadMac("src", "WinIslands.Mac", "UI", "IslandViewModel.cs");
        // 封面解码走线程池，并有版本号防止旧曲目结果覆盖新封面。
        Assert.Contains("_artworkLoadVersion", vm, StringComparison.Ordinal);
        Assert.Contains("Volatile.Read(ref _artworkLoadVersion)", vm, StringComparison.Ordinal);
        // 定时保存播放状态不阻塞 UI；退出时才同步落盘。
        Assert.Contains("Task.Run(store.Save)", vm, StringComparison.Ordinal);
        Assert.Contains("SavePlaybackState(synchronous: true)", vm, StringComparison.Ordinal);

        var store = ReadMac("src", "WinIslands.Core", "Services", "PlaybackStateStore.cs");
        Assert.Contains("SaveGate", store, StringComparison.Ordinal);
        Assert.Contains("File.Move(temp, path, overwrite: true)", store, StringComparison.Ordinal);
    }

    [Fact]
    public void BatteryPowerAutoLowPower_UsesMacOS11SafePmsetPolling()
    {
        var monitor = ReadMac("src", "WinIslands.Mac", "Services", "MacPowerMonitor.cs");
        Assert.Contains("\"/usr/bin/pmset\"", monitor, StringComparison.Ordinal);
        Assert.Contains("\"-g batt\"", monitor, StringComparison.Ordinal);
        Assert.Contains("'Battery Power'", monitor, StringComparison.Ordinal);
        // 读取电源必须离开 UI 线程，也不能同步等待子进程。
        Assert.Contains("Task.Run(ReadOnBattery)", monitor, StringComparison.Ordinal);
        Assert.DoesNotContain(".WaitForExit()", monitor, StringComparison.Ordinal);
        Assert.Contains("WaitForExit(2000)", monitor, StringComparison.Ordinal);
        foreach (var banned in new[] { "SMAppService", "NSProcessInfo", "IOPSCopyPowerSourcesInfo", "ScreenCaptureKit" })
            Assert.DoesNotContain(banned, monitor, StringComparison.Ordinal);

        var settings = ReadMac("src", "WinIslands.Core", "Services", "AppSettings.cs");
        Assert.Contains("AutoLowPowerOnBattery", settings, StringComparison.Ordinal);

        var vm = ReadMac("src", "WinIslands.Mac", "UI", "IslandViewModel.cs");
        Assert.Contains("_powerMonitor", vm, StringComparison.Ordinal);
        Assert.Contains("AutoLowPowerOnBattery", vm, StringComparison.Ordinal);
        // 电池供电时进度与时钟定时器必须降频。
        Assert.Contains("_progressTimer.Interval = low ? 500 : 200", vm, StringComparison.Ordinal);
        Assert.Contains("_widgetTimer.Interval = low ? 3000 : 1000", vm, StringComparison.Ordinal);

        var settingsXaml = ReadMac("src", "WinIslands.Mac", "Views", "SettingsWindow.axaml");
        Assert.Contains("AutoLowPowerBox", settingsXaml, StringComparison.Ordinal);

        var docs = ReadRepo("docs", "FEATURE_PARITY.md");
        Assert.Contains("pmset", docs, StringComparison.Ordinal);
        var perf = ReadRepo("docs", "PERFORMANCE_BUDGET.md");
        Assert.Contains("MacPowerMonitor", perf, StringComparison.Ordinal);
    }

    [Fact]
    public void PluginRuntime_StaggersStartupAndBacksOffRepeatedFailures()
    {
        var plugin = ReadMac("src", "WinIslands.Core", "Services", "PluginService.cs");
        // 首帧后插件错峰启动，最多延后 2 秒。
        Assert.Contains("Math.Min(2000, i * 100)", plugin, StringComparison.Ordinal);
        Assert.Contains("RunAfterDelayAsync", plugin, StringComparison.Ordinal);
        // 连续失败按 2x/4x/8x 退避，达到阈值自动暂停。
        Assert.Contains("ConsecutiveFailures", plugin, StringComparison.Ordinal);
        Assert.Contains("AutoPauseAfterFailures", plugin, StringComparison.Ordinal);
        Assert.Contains("1 << Math.Min", plugin, StringComparison.Ordinal);
        Assert.Contains("已自动暂停", plugin, StringComparison.Ordinal);
        // 成功一轮后恢复正常调度。
        Assert.Contains("ResetFailureBackoff(runtime)", plugin, StringComparison.Ordinal);
        // 仍然不能同步等待子进程。
        Assert.DoesNotContain(".WaitForExit()", plugin, StringComparison.Ordinal);

        var health = typeof(PluginHealthSnapshot);
        Assert.NotNull(health.GetProperty("ConsecutiveFailures"));
        Assert.NotNull(health.GetProperty("AutoPaused"));
    }

    [Fact]
    public void AllMacSources_AvoidMacOS12OnlyApis()
    {
        // 长期规则：任何 macOS 功能都必须支持 macOS 11 (Big Sur)。
        // 该测试扫描整个 macos/src（含 .cs 与 .axaml），新增文件也会自动纳入。
        var root = RepoRoot;
        var macSrc = Path.Combine(MacRoot, "src");
        Assert.True(Directory.Exists(macSrc), "macos/src missing");

        var banned = new[]
        {
            "ScreenCaptureKit", "SMAppService", "SCShareableContent",
            "NSWorkspace.OpenConfiguration",
            "IsMacOSVersionAtLeast(12", "IsMacOSVersionAtLeast(13", "IsMacOSVersionAtLeast(14",
            "#available(macOS 12", "#available(macOS 13", "#available(macOS 14",
        };

        var files = Directory.EnumerateFiles(macSrc, "*", SearchOption.AllDirectories)
            .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                     || p.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var symbol in banned)
            {
                if (text.Contains(symbol, StringComparison.Ordinal))
                    throw new Xunit.Sdk.XunitException(
                        $"macOS 11 兼容基线被破坏：{Path.GetRelativePath(root, file)} 使用了 {symbol}");
            }
        }

        // 源码仍保留双目标，但正式发布固定使用 net7.0（macOS 11+）。
        var csproj = File.ReadAllText(Path.Combine(macSrc, "WinIslands.Mac", "WinIslands.Mac.csproj"));
        Assert.Contains("net7.0", csproj, StringComparison.Ordinal);
        Assert.Contains("net10.0", csproj, StringComparison.Ordinal);
    }

    [Fact]
    public void StreamDeckPlugin_DeclaresMacOS11AndUsesSystemClipboard()
    {
        var manifest = ReadRepo("plugins", "streamdeck", "com.judekwong.winislands.sdPlugin", "manifest.json");
        Assert.Contains("\"Platform\": \"mac\"", manifest, StringComparison.Ordinal);
        Assert.Contains("\"MinimumVersion\": \"11\"", manifest, StringComparison.Ordinal);

        var plugin = ReadRepo("plugins", "streamdeck", "com.judekwong.winislands.sdPlugin", "bin", "plugin.js");
        Assert.Contains("/usr/bin/pbpaste", plugin, StringComparison.Ordinal);
        Assert.Contains("process.platform === 'darwin'", plugin, StringComparison.Ordinal);
        // macOS 分支必须在 Windows 回退之前处理剪贴板。
        var darwinBranch = plugin.IndexOf("process.platform === 'darwin'", StringComparison.Ordinal);
        var windowsBranch = plugin.IndexOf("process.platform !== 'win32'", StringComparison.Ordinal);
        Assert.True(darwinBranch >= 0 && windowsBranch > darwinBranch);

        var installer = ReadRepo("plugins", "streamdeck", "install.sh");
        Assert.Contains("com.elgato.StreamDeck/Plugins", installer, StringComparison.Ordinal);
        Assert.Contains("ditto", installer, StringComparison.Ordinal);
    }
}
