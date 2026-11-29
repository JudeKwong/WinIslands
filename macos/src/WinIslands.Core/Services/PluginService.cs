using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WinIslands.Services;

/// <summary>
/// 本地插件清单。插件通过独立的本地进程运行，主程序只读取组件输出，不加载第三方代码。
/// </summary>
public sealed class PluginManifest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "";

    [JsonPropertyName("entry")]
    public string Entry { get; set; } = "";

    [JsonPropertyName("arguments")]
    public List<string> Arguments { get; set; } = new();

    /// <summary>
    /// 可选解释器命令（如 python3、/bin/zsh、node）。设置后入口文件会作为该解释器的第一个参数执行，
    /// 不再依赖入口扩展名。macOS 插件用它运行 Python / Node / Ruby 等脚本。
    /// </summary>
    [JsonPropertyName("interpreter")]
    public string Interpreter { get; set; } = "";

    [JsonPropertyName("permissions")]
    public List<string> Permissions { get; set; } = new();

    [JsonPropertyName("config")]
    public Dictionary<string, string> Config { get; set; } = new();

    [JsonPropertyName("config_schema")]
    public JsonElement? ConfigSchema { get; set; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    [JsonPropertyName("working_directory")]
    public string WorkingDirectory { get; set; } = "";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("run_at_startup")]
    public bool RunAtStartup { get; set; } = true;

    [JsonPropertyName("interval_seconds")]
    public int IntervalSeconds { get; set; }

    [JsonPropertyName("timeout_seconds")]
    public int TimeoutSeconds { get; set; } = 10;

    [JsonPropertyName("max_output_kb")]
    public int MaxOutputKb { get; set; } = 256;

    [JsonIgnore]
    public string DirectoryPath { get; set; } = "";

    [JsonIgnore]
    public string ManifestPath { get; set; } = "";

    [JsonIgnore]
    public string PermissionSummary => Permissions.Count == 0 ? "无额外权限" : string.Join(", ", Permissions);
}

/// <summary>
/// 插件单次运行输出的一个灵动岛组件。
/// </summary>
public sealed class PluginComponentSpec
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "\uE8D6";

    [JsonPropertyName("image")]
    public string Image { get; set; } = "";

    [JsonPropertyName("progress")]
    public double? Progress { get; set; }

    [JsonPropertyName("color")]
    public string Color { get; set; } = "";

    [JsonPropertyName("click_action")]
    public string ClickAction { get; set; } = "";

    [JsonPropertyName("click_value")]
    public string ClickValue { get; set; } = "";

    [JsonPropertyName("tooltip")]
    public string ToolTip { get; set; } = "";

    [JsonPropertyName("show_when_playing")]
    public bool ShowWhenPlaying { get; set; } = true;

    [JsonPropertyName("show_when_idle")]
    public bool ShowWhenIdle { get; set; } = true;

    [JsonPropertyName("order")]
    public int Order { get; set; }
}

public sealed class PluginOutput
{
    [JsonPropertyName("components")]
    public List<PluginComponentSpec>? Components { get; set; }
}

public sealed class PluginComponentsChangedEventArgs : EventArgs
{
    public string PluginId { get; }
    public IReadOnlyList<PluginComponentSpec> Components { get; }

    public PluginComponentsChangedEventArgs(string pluginId, IReadOnlyList<PluginComponentSpec> components)
    {
        PluginId = pluginId;
        Components = components;
    }
}

/// <summary>插件健康状态快照（供插件管理界面显示）。</summary>
public sealed class PluginHealthSnapshot
{
    public string PluginId { get; init; } = "";
    public bool IsRunning { get; init; }
    public DateTime? LastSuccessTime { get; init; }
    public long LastDurationMs { get; init; }
    public int FailureCount { get; init; }
    public int ConsecutiveFailures { get; init; }
    public bool AutoPaused { get; init; }
    public string? LastError { get; init; }
}

/// <summary>
/// 本地组件插件管理器。
/// 搜索顺序：%APPDATA%\WinIslands\plugins，然后 exe 同级 plugins。
/// 每个子目录中的 plugin.json 定义一个插件，插件进程的 stdout 返回组件 JSON。
/// </summary>
public sealed class PluginService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly object _gate = new();
    private readonly List<PluginManifest> _plugins = new();
    private readonly List<PluginRuntime> _runtimes = new();
    private readonly CancellationTokenSource _lifetime = new();
    private bool _started;
    private bool _disposed;
    private volatile bool _suspended;

    public event EventHandler<PluginComponentsChangedEventArgs>? ComponentsChanged;

    /// <summary>重新扫描完成后触发（插件被启用/禁用/导入/新建后，主程序可借此清理失效的岛组件）。</summary>
    public event EventHandler? PluginsReloaded;

    public IReadOnlyList<PluginManifest> Plugins
    {
        get { lock (_gate) return _plugins.ToArray(); }
    }

    public void Start()
    {
        if (_disposed) return;
        lock (_gate)
        {
            if (_started) return;
            _started = true;
        }
        Reload();
    }

    /// <summary>重新扫描本地插件目录；新增、删除或修改插件后调用即可生效。</summary>
    public void Reload()
    {
        if (_disposed) return;
        var old = new List<PluginRuntime>();
        lock (_gate)
        {
            old.AddRange(_runtimes);
            _runtimes.Clear();
            _plugins.Clear();
        }
        foreach (var runtime in old) runtime.Dispose();

        var discovered = DiscoverPlugins();
        var runtimes = new List<PluginRuntime>();
        lock (_gate)
        {
            _plugins.AddRange(discovered);
            foreach (var manifest in discovered.Where(p => p.Enabled))
                runtimes.Add(new PluginRuntime(manifest));
            _runtimes.AddRange(runtimes);
        }

        // 启动错峰：每个插件最多延后 2 秒，避免首帧同时拉起大量子进程。
        for (var i = 0; i < runtimes.Count; i++)
            StartRuntime(runtimes[i], Math.Min(2000, i * 100));
        AppLogger.Info($"Plugin scan complete: {discovered.Count} manifest(s), {runtimes.Count} enabled");
        PluginsReloaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>启用或禁用插件，并立即重新扫描。</summary>
    public bool SetEnabled(string pluginId, bool enabled)
    {
        var manifest = Plugins.FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.ManifestPath) || !File.Exists(manifest.ManifestPath))
            return false;
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifest.ManifestPath));
            if (node is null) return false;
            node["enabled"] = enabled;
            File.WriteAllText(manifest.ManifestPath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            manifest.Enabled = enabled;
            Reload();
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin enable state update failed [{pluginId}]: {ex.Message}");
            return false;
        }
    }

    /// <summary>写入插件参数(config)并立即重新扫描，使环境变量与间隔等生效。</summary>
    public bool SetConfig(string pluginId, IReadOnlyDictionary<string, string> config)
    {
        var manifest = Plugins.FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.ManifestPath) || !File.Exists(manifest.ManifestPath))
            return false;
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifest.ManifestPath));
            if (node is null) return false;
            var cfgNode = new System.Text.Json.Nodes.JsonObject();
            foreach (var pair in config) cfgNode[pair.Key] = pair.Value;
            node["config"] = cfgNode;
            File.WriteAllText(manifest.ManifestPath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            manifest.Config = new Dictionary<string, string>(config, StringComparer.OrdinalIgnoreCase);
            Reload();
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin config update failed [{pluginId}]: {ex.Message}");
            return false;
        }
    }

    /// <summary>将插件目录打包为 zip（plugin.json 位于压缩包根目录），便于分发。</summary>
    public bool ExportPlugin(string pluginId, string destZip)
    {
        var manifest = Plugins.FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.DirectoryPath) || !Directory.Exists(manifest.DirectoryPath))
            return false;
        try
        {
            var dir = Path.GetFullPath(manifest.DirectoryPath);
            if (File.Exists(destZip)) File.Delete(destZip);
            ZipFile.CreateFromDirectory(dir, destZip, CompressionLevel.Optimal, includeBaseDirectory: false);
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin export failed [{pluginId}]: {ex.Message}");
            return false;
        }
    }

    /// <summary>从 zip 导入插件到用户插件目录（不覆盖已存在插件）。</summary>
    public bool ImportPlugin(string zipPath)
        => ImportPlugin(zipPath, replaceExisting: false, out _);

    /// <summary>
    /// 从 zip 导入插件。先在 staging 目录完整解压、校验入口与 sha256，再原子替换目标目录，
    /// 避免升级失败时留下半个插件。replaceExisting 为 true 时保留已导入的 enabled / config。
    /// </summary>
    public bool ImportPlugin(string zipPath, bool replaceExisting, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
        {
            error = "插件包不存在";
            return false;
        }

        var targetRoot = Path.GetFullPath(AppPaths.PluginsDir);
        string? staging = null;
        string? backup = null;
        try
        {
            Directory.CreateDirectory(targetRoot);
            staging = Path.Combine(targetRoot, ".staging-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);

            PluginManifest manifest;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                var manifestEntry = archive.Entries.FirstOrDefault(e => e.FullName.Equals("plugin.json", StringComparison.OrdinalIgnoreCase));
                if (manifestEntry is null)
                    manifestEntry = archive.Entries.FirstOrDefault(e =>
                        e.FullName.EndsWith("/plugin.json", StringComparison.OrdinalIgnoreCase));
                if (manifestEntry is null)
                {
                    error = "压缩包中没有 plugin.json";
                    return false;
                }

                using (var stream = manifestEntry.Open())
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                    manifest = JsonSerializer.Deserialize<PluginManifest>(reader.ReadToEnd(), JsonOptions) ?? new PluginManifest();

                manifest.Id = (manifest.Id ?? "").Trim();
                manifest.Entry = (manifest.Entry ?? "").Trim();
                if (!Regex.IsMatch(manifest.Id, "^[A-Za-z0-9._-]{1,80}$"))
                {
                    error = "plugin.json 中的 id 不合法";
                    return false;
                }
                if (string.IsNullOrWhiteSpace(manifest.Entry))
                {
                    error = "plugin.json 缺少 entry";
                    return false;
                }
                if (!IsSupportedEntry(manifest.Entry, HostPlatform, manifest.Interpreter))
                {
                    error = HostPlatform == PluginHostPlatform.MacOS
                        ? $"入口 {manifest.Entry} 不适用于 macOS（可用 .sh/.command/.py 或设置 interpreter）"
                        : $"入口 {manifest.Entry} 不适用于 Windows";
                    return false;
                }

                // 兼容“导出时带基目录”的压缩包：压缩包内文件统一位于 manifestEntry 所在子文件夹下时，剥掉第一层
                var baseFolder = Path.GetDirectoryName(manifestEntry.FullName.Replace('/', Path.DirectorySeparatorChar)) ?? "";
                var stagingPrefix = staging.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var entry in archive.Entries)
                {
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                    var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    if (!string.IsNullOrEmpty(baseFolder)
                        && relative.StartsWith(baseFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        relative = relative[(baseFolder.Length + 1)..];
                    var dest = Path.GetFullPath(Path.Combine(staging, relative));
                    if (!dest.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        error = "压缩包包含越界路径";
                        return false;
                    }

                    var destDir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                    using (var src = entry.Open())
                    using (var dst = File.Create(dest))
                        src.CopyTo(dst);

                    // zip 未保留执行位时，macOS 原生无扩展名入口会无法启动；能读到 Unix mode 就恢复它。
                    var unixMode = (entry.ExternalAttributes >> 16) & 0xFFF;
                    if (!OperatingSystem.IsWindows() && (unixMode & 0x49) != 0)
                    {
                        try { File.SetUnixFileMode(dest, (UnixFileMode)unixMode); } catch { }
                    }
                }
            }

            var extractedEntry = Path.GetFullPath(Path.Combine(staging, manifest.Entry));
            var stagingRoot = staging.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!extractedEntry.StartsWith(stagingRoot, StringComparison.OrdinalIgnoreCase) || !File.Exists(extractedEntry))
            {
                error = "压缩包中缺少入口文件 " + manifest.Entry;
                return false;
            }

            if (!string.IsNullOrWhiteSpace(manifest.Sha256))
            {
                var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(extractedEntry)));
                if (!string.Equals(actual, manifest.Sha256.Replace("-", ""), StringComparison.OrdinalIgnoreCase))
                {
                    error = "入口文件 SHA-256 与 plugin.json 不一致";
                    return false;
                }
            }

            var targetDir = Path.GetFullPath(Path.Combine(targetRoot, manifest.Id));
            var rootPrefix = targetRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!targetDir.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                error = "非法插件 ID";
                return false;
            }

            if (Directory.Exists(targetDir))
            {
                if (!replaceExisting)
                {
                    error = "同名插件已存在";
                    return false;
                }

                // 升级时保留用户改过的启用状态与配置。
                TryMergeUserState(Path.Combine(targetDir, "plugin.json"), Path.Combine(staging, "plugin.json"));

                backup = targetDir + ".backup-" + Guid.NewGuid().ToString("N");
                Directory.Move(targetDir, backup);
            }

            Directory.Move(staging, targetDir);
            staging = null;
            if (backup is not null)
            {
                try { Directory.Delete(backup, recursive: true); } catch { }
                backup = null;
            }

            Reload();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            AppLogger.Warn($"Plugin import failed: {ex.Message}");
            return false;
        }
        finally
        {
            if (staging is not null)
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
            }
            if (backup is not null)
            {
                try { if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true); } catch { }
            }
        }
    }

    /// <summary>升级时把旧插件的 enabled / config 合并进新 manifest，避免用户设置被覆盖。</summary>
    private static void TryMergeUserState(string existingManifestPath, string incomingManifestPath)
    {
        try
        {
            if (!File.Exists(existingManifestPath) || !File.Exists(incomingManifestPath)) return;
            var oldNode = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(existingManifestPath)) as System.Text.Json.Nodes.JsonObject;
            var newNode = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(incomingManifestPath)) as System.Text.Json.Nodes.JsonObject;
            if (oldNode is null || newNode is null) return;

            if (oldNode.TryGetPropertyValue("enabled", out var enabled) && enabled is not null)
                newNode["enabled"] = CloneJsonNode(enabled);
            if (oldNode.TryGetPropertyValue("config", out var config) && config is not null)
                newNode["config"] = CloneJsonNode(config);

            File.WriteAllText(incomingManifestPath, newNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin user state merge failed: {ex.Message}");
        }
    }

    // JsonNode.DeepClone() is unavailable on net7.0 (our macOS 11 channel), so round-trip the node.
    private static System.Text.Json.Nodes.JsonNode? CloneJsonNode(System.Text.Json.Nodes.JsonNode node)
        => System.Text.Json.Nodes.JsonNode.Parse(node.ToJsonString());

    /// <summary>新建最小插件模板（plugin.json + 平台入口脚本）到用户插件目录；成功返回 null，失败返回错误信息。</summary>
    public string? CreateTemplatePlugin(string pluginId, string name)
    {
        pluginId = (pluginId ?? "").Trim();
        name = string.IsNullOrWhiteSpace(name) ? pluginId : name.Trim();
        if (!Regex.IsMatch(pluginId, "^[A-Za-z0-9._-]{1,80}$"))
            return "插件 ID 只能包含字母、数字、点、横线与下划线（1-80 字符）";
        if (Plugins.Any(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase)))
            return "同名插件已存在";
        try
        {
            var targetDir = Path.GetFullPath(Path.Combine(AppPaths.PluginsDir, pluginId));
            var rootPrefix = Path.GetFullPath(AppPaths.PluginsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!targetDir.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                return "非法插件 ID";
            Directory.CreateDirectory(targetDir);

            var isMac = OperatingSystem.IsMacOS();
            var entryName = isMac ? "run.sh" : "run.ps1";
            var manifest = new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = pluginId,
                ["name"] = name,
                ["version"] = "1.0.0",
                ["description"] = "A WinIslands plugin component.",
                ["author"] = "user",
                ["entry"] = entryName,
                ["arguments"] = new System.Text.Json.Nodes.JsonArray(),
                ["permissions"] = new System.Text.Json.Nodes.JsonArray(),
                ["config"] = new System.Text.Json.Nodes.JsonObject(),
                ["config_schema"] = new System.Text.Json.Nodes.JsonObject(),
                ["enabled"] = true,
                ["run_at_startup"] = true,
                ["interval_seconds"] = 60,
                ["timeout_seconds"] = 10,
                ["max_output_kb"] = 64,
            };
            File.WriteAllText(Path.Combine(targetDir, "plugin.json"),
                manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            if (isMac)
            {
                const string templateSh = "#!/bin/sh\n" +
                    "# WinIslands 插件最小模板：只向 stdout 输出一个 JSON 对象。\n" +
                    "# 组件字段：id / text / icon / progress / color / tooltip / click_action / click_value / order\n" +
                    "#          / show_when_playing / show_when_idle\n" +
                    "printf '%s\\n' '{\"components\":[{\"id\":\"sample\",\"text\":\"你好，WinIslands！\",\"icon\":\"✨\",\"tooltip\":\"修改 run.sh 即可自定义\",\"order\":100,\"show_when_playing\":true,\"show_when_idle\":true}]}'\n";
                var shPath = Path.Combine(targetDir, entryName);
                File.WriteAllText(shPath, templateSh, new System.Text.UTF8Encoding(false));
                try
                {
                    File.SetUnixFileMode(shPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                        UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
                catch { }
            }
            else
            {
                const string templatePs1 = @"[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$ErrorActionPreference = 'SilentlyContinue'

# WinIslands 插件最小模板：向 stdout 输出 JSON 组件即可。
# 组件字段：id / text / icon / progress / color / tooltip / click_action / click_value / order
#          / show_when_playing / show_when_idle
$component = @{
    id                 = 'sample'
    text               = '你好，WinIslands！'
    icon               = '✨'
    tooltip            = '这是一个插件组件，修改 run.ps1 即可自定义'
    order              = 100
    show_when_playing  = $true
    show_when_idle     = $true
}

@{ components = @($component) } | ConvertTo-Json -Compress -Depth 6
";
                File.WriteAllText(Path.Combine(targetDir, "run.ps1"), templatePs1, new System.Text.UTF8Encoding(false));
            }

            Reload();
            return null;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin template creation failed [{pluginId}]: {ex.Message}");
            return "创建失败：" + ex.Message;
        }
    }

    /// <summary>获取插件健康状态快照；插件未加载(禁用/未发现)时返回 null。</summary>
    public PluginHealthSnapshot? GetHealth(string pluginId)
    {
        lock (_gate)
        {
            var runtime = _runtimes.FirstOrDefault(r => string.Equals(r.Manifest.Id, pluginId, StringComparison.OrdinalIgnoreCase));
            if (runtime is null) return null;
            return new PluginHealthSnapshot
            {
                PluginId = runtime.Manifest.Id,
                IsRunning = Volatile.Read(ref runtime.Running) != 0,
                LastSuccessTime = runtime.LastSuccessTime,
                LastDurationMs = runtime.LastDurationMs,
                FailureCount = runtime.FailureCount,
                ConsecutiveFailures = runtime.ConsecutiveFailures,
                AutoPaused = runtime.AutoPaused,
                LastError = runtime.LastError,
            };
        }
    }

    /// <summary>重启单个插件：停掉旧进程与定时器，用同一清单重新拉起。禁用/未加载时返回 false。</summary>
    public bool Restart(string pluginId)
    {
        PluginManifest? manifest;
        lock (_gate)
        {
            var runtime = _runtimes.FirstOrDefault(r => string.Equals(r.Manifest.Id, pluginId, StringComparison.OrdinalIgnoreCase));
            if (runtime is not null)
            {
                manifest = runtime.Manifest;
                _runtimes.Remove(runtime);
                runtime.Dispose();
            }
            else
            {
                manifest = _plugins.FirstOrDefault(p => string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
            }
            if (manifest is null || !manifest.Enabled) return manifest is not null && !manifest.Enabled;
            var fresh = new PluginRuntime(manifest);
            _runtimes.Add(fresh);
            StartRuntime(fresh);
        }
        AppLogger.Info($"Plugin restarted: {pluginId}");
        return true;
    }

    private List<PluginManifest> DiscoverPlugins()
    {
        var result = new List<PluginManifest>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = GetSearchDirectories().ToArray();
        AppLogger.Info($"Plugin search dirs: {string.Join(" | ", directories)}");
        foreach (var directory in directories)
        {
            if (!Directory.Exists(directory)) continue;
            foreach (var manifestPath in Directory.EnumerateFiles(directory, "plugin.json", SearchOption.AllDirectories))
            {
                var manifest = LoadManifest(manifestPath);
                if (manifest is null || !seen.Add(manifest.Id)) continue;
                result.Add(manifest);
            }
        }
        return result;
    }

    private static IEnumerable<string> GetSearchDirectories()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in new[]
                 {
                     AppPaths.PluginsDir,
                     AppPaths.PortablePluginsDir,
                     Path.Combine(AppContext.BaseDirectory, "plugins"),
                 })
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            string fullPath;
            try { fullPath = Path.GetFullPath(directory); }
            catch { continue; }
            if (seen.Add(fullPath)) yield return fullPath;
        }
    }
    private static PluginManifest? LoadManifest(string manifestPath)
    {
        try
        {
            var pluginDirectory = Path.GetDirectoryName(manifestPath)!;
            var manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath), JsonOptions);
            if (manifest is null) return null;
            manifest.Id = manifest.Id.Trim();
            manifest.Name = string.IsNullOrWhiteSpace(manifest.Name) ? manifest.Id : manifest.Name.Trim();
            manifest.Entry = manifest.Entry.Trim();
            manifest.DirectoryPath = pluginDirectory;
            manifest.ManifestPath = manifestPath;
            manifest.IntervalSeconds = Math.Clamp(manifest.IntervalSeconds, 0, 86400);
            manifest.TimeoutSeconds = Math.Clamp(manifest.TimeoutSeconds, 1, 120);
            manifest.MaxOutputKb = Math.Clamp(manifest.MaxOutputKb, 1, 1024);

            if (string.IsNullOrWhiteSpace(manifest.Id) ||
                !Regex.IsMatch(manifest.Id, "^[A-Za-z0-9._-]{1,80}$") ||
                string.IsNullOrWhiteSpace(manifest.Entry))
            {
                AppLogger.Warn($"Plugin manifest invalid: {manifestPath}");
                return null;
            }

            var entry = ResolveEntryPath(manifest);
            if (entry is null || !File.Exists(entry) || !IsSupportedEntry(entry, HostPlatform, manifest.Interpreter))
            {
                AppLogger.Warn($"Plugin entry invalid: {manifestPath} -> {manifest.Entry}");
                return null;
            }

            if (!string.IsNullOrWhiteSpace(manifest.Sha256))
            {
                var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(entry)));
                if (!string.Equals(actual, manifest.Sha256.Replace("-", ""), StringComparison.OrdinalIgnoreCase))
                {
                    AppLogger.Warn($"Plugin SHA-256 mismatch: {manifestPath}");
                    return null;
                }
            }

            return manifest;
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Plugin manifest load failed: {manifestPath}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 插件宿主平台。显式传入是为了让 Windows 上的交叉构建也能测试 macOS 入口规则。
    /// </summary>
    internal enum PluginHostPlatform
    {
        Auto,
        Windows,
        MacOS,
    }

    internal static PluginHostPlatform HostPlatform
        => OperatingSystem.IsMacOS() ? PluginHostPlatform.MacOS : PluginHostPlatform.Windows;

    internal static bool IsSupportedEntry(string path)
        => IsSupportedEntry(path, HostPlatform, null);

    internal static bool IsSupportedEntry(string path, PluginHostPlatform platform, string? interpreter)
    {
        if (platform == PluginHostPlatform.Auto)
            platform = HostPlatform;

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (platform == PluginHostPlatform.Windows)
        {
            // Windows 插件入口保持原有模型：可执行文件或系统脚本宿主。
            return extension is ".exe" or ".cmd" or ".bat" or ".ps1" or ".com";
        }

        // macOS：显式解释器可以运行任意文本入口（如 main.py + python3）。
        if (!string.IsNullOrWhiteSpace(interpreter))
            return true;

        // macOS 原生脚本入口：由 /bin/sh、/bin/zsh、/bin/bash 执行。
        if (extension is ".sh" or ".command" or ".zsh" or ".bash")
            return true;

        // 常见解释型脚本：使用系统自带或 Homebrew 的解释器。
        if (extension is ".py" or ".rb" or ".pl" or ".js" or ".mjs")
            return true;

        // 无扩展名的 Unix 可执行文件；运行前会检查执行位。
        return extension.Length == 0;
    }

    private static string? ResolveEntryPath(PluginManifest manifest)
    {
        try
        {
            var root = Path.GetFullPath(manifest.DirectoryPath);
            var entry = Path.GetFullPath(Path.Combine(root, manifest.Entry));
            var prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return entry.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? entry : null;
        }
        catch { return null; }
    }

    private void StartRuntime(PluginRuntime runtime, int startupDelayMs = 0)
    {
        if (runtime.Manifest.RunAtStartup && !_suspended)
        {
            if (startupDelayMs <= 0)
                _ = RunAsync(runtime, runtime.Cancellation.Token);
            else
                _ = RunAfterDelayAsync(runtime, startupDelayMs);
        }

        if (runtime.Manifest.IntervalSeconds > 0 && !_suspended)
            ScheduleRuntimeTimer(runtime, startupDelayMs);
    }

    private async Task RunAfterDelayAsync(PluginRuntime runtime, int delayMs)
    {
        try
        {
            await Task.Delay(delayMs, runtime.Cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (runtime.AutoPaused) return;
        await RunAsync(runtime, runtime.Cancellation.Token).ConfigureAwait(false);
    }

    private void ScheduleRuntimeTimer(PluginRuntime runtime, int initialDelayMs = 0)
    {
        if (runtime.AutoPaused) return;
        var interval = TimeSpan.FromSeconds(runtime.Manifest.IntervalSeconds);
        var due = interval + TimeSpan.FromMilliseconds(Math.Max(0, initialDelayMs));
        var period = interval;
        runtime.Timer = new System.Threading.Timer(_ =>
        {
            if (!_suspended) _ = RunAsync(runtime, runtime.Cancellation.Token);
        }, null, due, period);
    }

    /// <summary>
    /// 连续失败时按 2x/4x/8x 退避，最多 8 倍间隔；连续失败达到
    /// <see cref="AutoPauseAfterFailures"/> 次后暂停自动运行，等待用户重启。
    /// </summary>
    private const int AutoPauseAfterFailures = 8;

    private void RecordFailure(PluginRuntime runtime, string message)
    {
        if (_disposed) return;
        runtime.FailureCount++;
        runtime.ConsecutiveFailures++;
        runtime.LastError = message;
        if (runtime.ConsecutiveFailures >= AutoPauseAfterFailures)
        {
            runtime.AutoPaused = true;
            runtime.LastError = message + $"（连续失败 {runtime.ConsecutiveFailures} 次，已自动暂停）";
            lock (_gate)
            {
                runtime.Timer?.Dispose();
                runtime.Timer = null;
            }
            AppLogger.Warn($"Plugin auto-paused after {runtime.ConsecutiveFailures} consecutive failures: {runtime.Manifest.Id}");
            return;
        }

        BackoffRuntimeTimer(runtime);
    }

    private void BackoffRuntimeTimer(PluginRuntime runtime)
    {
        if (_disposed || runtime.Manifest.IntervalSeconds <= 0 || _suspended) return;
        var factor = Math.Min(8, 1 << Math.Min(runtime.ConsecutiveFailures, 3));
        lock (_gate)
        {
            runtime.Timer?.Dispose();
            runtime.Timer = null;
        }
        var interval = TimeSpan.FromSeconds(runtime.Manifest.IntervalSeconds * factor);
        runtime.Timer = new System.Threading.Timer(_ =>
        {
            if (!_suspended) _ = RunAsync(runtime, runtime.Cancellation.Token);
        }, null, interval, interval);
    }

    private void ResetFailureBackoff(PluginRuntime runtime)
    {
        if (runtime.ConsecutiveFailures == 0) return;
        runtime.ConsecutiveFailures = 0;
        if (runtime.Manifest.IntervalSeconds <= 0 || _suspended) return;
        lock (_gate)
        {
            runtime.Timer?.Dispose();
            runtime.Timer = null;
        }
        ScheduleRuntimeTimer(runtime);
    }

    /// <summary>
    /// 岛不可见时暂停插件的周期运行，避免后台空跑占 CPU / 唤醒磁盘；
    /// 恢复时按原间隔重新排程（不补跑错过的轮次）。
    /// </summary>
    public void SetSuspended(bool suspended)
    {
        if (_disposed || _suspended == suspended) return;
        _suspended = suspended;
        lock (_gate)
        {
            foreach (var runtime in _runtimes)
            {
                runtime.Timer?.Dispose();
                runtime.Timer = null;
                if (!suspended && runtime.Manifest.IntervalSeconds > 0)
                    ScheduleRuntimeTimer(runtime);
            }
        }
    }

    /// <summary>
    /// 插件运行期间的后台资源守卫：每 2 秒采样进程树内存与单核 CPU，
    /// 超过 512 MB 或持续 50% 以上即强杀整棵进程树，并向调用方返回可读原因。
    /// </summary>
    private static async Task<string?> MonitorResourcesAsync(Process process, CancellationToken token)
    {
        var streak = 0;
        var lastCpu = TimeSpan.Zero;
        var lastAt = DateTime.UtcNow;
        try { lastCpu = process.TotalProcessorTime; } catch { return null; }

        // 100ms 一次退出探测，保证短命插件不被拖延；真正的采样仍按 2 秒间隔。
        var nextSampleAt = DateTime.UtcNow.AddMilliseconds(PluginResourceGuard.SampleIntervalMilliseconds);
        while (true)
        {
            try { if (process.HasExited) return null; } catch { return null; }

            var now = DateTime.UtcNow;
            if (now >= nextSampleAt)
            {
                nextSampleAt = now.AddMilliseconds(PluginResourceGuard.SampleIntervalMilliseconds);

                TimeSpan cpu;
                try { cpu = process.TotalProcessorTime; } catch { return null; }
                var percent = PluginResourceGuard.CpuPercent(cpu - lastCpu, now - lastAt);
                lastCpu = cpu;
                lastAt = now;

                var memory = PluginProcessTree.ReadTreeBytes(process);
                streak = PluginResourceGuard.NextCpuStreak(percent, streak);
                var verdict = PluginResourceGuard.Evaluate(memory, streak);
                if (verdict != PluginResourceVerdict.Ok)
                {
                    var reason = PluginResourceGuard.Describe(verdict, memory, percent);
                    TryKill(process);
                    return reason;
                }
            }

            try { await Task.Delay(100, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return null; }
        }
    }
    private async Task RunAsync(PluginRuntime runtime, CancellationToken cancellationToken)
    {
        if (runtime.AutoPaused) return;
        if (Interlocked.CompareExchange(ref runtime.Running, 1, 0) != 0) return;
        var startedAt = DateTime.UtcNow;
        runtime.LastError = null; // 新一轮运行开始，清空上次错误（失败次数保留，便于观察稳定性）
        try
        {
            var manifest = runtime.Manifest;
            AppLogger.Info($"Plugin starting: {manifest.Id}");
            var startInfo = BuildStartInfo(manifest);
            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                RecordFailure(runtime, "启动失败");
                AppLogger.Warn($"Plugin failed to start: {manifest.Id}");
                return;
            }
            AppLogger.Info($"Plugin process started: {manifest.Id}");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(manifest.TimeoutSeconds));
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            var resourceTask = MonitorResourcesAsync(process, timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                // 宿主退出 / 插件被停用导致的取消不算失败，也不能复活定时器。
                if (_disposed || cancellationToken.IsCancellationRequested || _lifetime.IsCancellationRequested)
                    return;
                RecordFailure(runtime, "运行超时");
                AppLogger.Warn($"Plugin timed out: {manifest.Id} ({manifest.TimeoutSeconds}s)");
                return;
            }

            var resourceViolation = await resourceTask;
            if (resourceViolation is not null)
            {
                RecordFailure(runtime, resourceViolation);
                AppLogger.Warn($"Plugin killed by resource guard [{manifest.Id}]: {resourceViolation}");
                return;
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            AppLogger.Info($"Plugin process exited: {manifest.Id}, code={process.ExitCode}, stdout={stdout.Length}");
            if (!string.IsNullOrWhiteSpace(stderr))
                AppLogger.Warn($"Plugin stderr [{manifest.Id}]: {Limit(stderr, 1000)}");
            if (process.ExitCode != 0)
            {
                RecordFailure(runtime, $"退出码 {process.ExitCode}");
                AppLogger.Warn($"Plugin exited with code {process.ExitCode}: {manifest.Id}");
            }

            var components = ParseOutput(manifest.Id, stdout, manifest.MaxOutputKb * 1024);
            AppLogger.Info($"Plugin output parsed: {components?.Count.ToString() ?? "null"}, chars={stdout.Length}");
            if (components is not null)
            {
                AppLogger.Debug($"Plugin components updated [{manifest.Id}]: {components.Count}");
                ComponentsChanged?.Invoke(this, new PluginComponentsChangedEventArgs(manifest.Id, components));
            }

            // 无论是否输出组件，只要正常退出就记为一次成功，方便观察“最后运行时间/耗时”
            runtime.LastSuccessTime = DateTime.UtcNow;
            runtime.LastDurationMs = (long)(DateTime.UtcNow - startedAt).TotalMilliseconds;
            ResetFailureBackoff(runtime);
        }
        catch (Exception ex)
        {
            RecordFailure(runtime, Limit(ex.Message, 300));
            AppLogger.Warn($"Plugin run failed [{(runtime.Manifest.Id)}]: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref runtime.Running, 0);
        }
    }


    private ProcessStartInfo BuildStartInfo(PluginManifest manifest)
        => BuildStartInfo(manifest, HostPlatform);

    internal static ProcessStartInfo BuildStartInfo(PluginManifest manifest, PluginHostPlatform platform)
    {
        if (platform == PluginHostPlatform.Auto)
            platform = HostPlatform;

        var entry = ResolveEntryPath(manifest)
            ?? throw new InvalidOperationException("插件入口不在插件目录内：" + manifest.Entry);

        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new System.Text.UTF8Encoding(false),
            StandardErrorEncoding = new System.Text.UTF8Encoding(false),
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = ResolveWorkingDirectory(manifest),
        };

        if (platform == PluginHostPlatform.MacOS)
            ConfigureMacEntry(startInfo, manifest, entry);
        else
            ConfigureWindowsEntry(startInfo, manifest, entry);

        startInfo.Environment["WINISLANDS_PLUGIN_ID"] = manifest.Id;
        startInfo.Environment["WINISLANDS_PLUGIN_DIR"] = manifest.DirectoryPath;
        startInfo.Environment["WINISLANDS_PLUGIN_OS"] = platform == PluginHostPlatform.MacOS ? "macos" : "windows";
        if (!string.IsNullOrWhiteSpace(AppPaths.AppDataDir))
            startInfo.Environment["WINISLANDS_DATA_DIR"] = AppPaths.AppDataDir;

        foreach (var pair in manifest.Config)
        {
            var key = "WINISLANDS_PLUGIN_CONFIG_" + new string(pair.Key.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(key)) startInfo.Environment[key] = pair.Value ?? string.Empty;
        }
        foreach (var argument in manifest.Arguments)
            startInfo.ArgumentList.Add(ExpandArgument(argument, manifest));
        return startInfo;
    }

    /// <summary>Windows 入口：保持 exe / cmd / bat / ps1 的原有宿主映射。</summary>
    private static void ConfigureWindowsEntry(ProcessStartInfo startInfo, PluginManifest manifest, string entry)
    {
        var extension = Path.GetExtension(entry).ToLowerInvariant();
        if (extension == ".ps1")
        {
            startInfo.FileName = "powershell.exe";
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(entry);
        }
        else if (extension is ".cmd" or ".bat")
        {
            startInfo.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            startInfo.ArgumentList.Add("/d");
            startInfo.ArgumentList.Add("/s");
            startInfo.ArgumentList.Add("/c");
            startInfo.ArgumentList.Add(entry);
        }
        else
        {
            startInfo.FileName = entry;
        }
    }

    /// <summary>
    /// macOS 入口：不依赖 Windows 的 exe/cmd/ps1。
    /// 支持 .sh/.command/.zsh/.bash、Python/Node/Ruby/Perl 脚本、显式 interpreter，
    /// 以及带执行位的无扩展名原生可执行文件。
    /// </summary>
    private static void ConfigureMacEntry(ProcessStartInfo startInfo, PluginManifest manifest, string entry)
    {
        var extension = Path.GetExtension(entry).ToLowerInvariant();

        if (!string.IsNullOrWhiteSpace(manifest.Interpreter))
        {
            startInfo.FileName = manifest.Interpreter.Trim();
            startInfo.ArgumentList.Add(entry);
            return;
        }

        switch (extension)
        {
            case ".zsh":
                startInfo.FileName = File.Exists("/bin/zsh") ? "/bin/zsh" : "/bin/sh";
                startInfo.ArgumentList.Add(entry);
                return;
            case ".bash":
                startInfo.FileName = File.Exists("/bin/bash") ? "/bin/bash" : "/bin/sh";
                startInfo.ArgumentList.Add(entry);
                return;
            case ".sh":
            case ".command":
                startInfo.FileName = "/bin/sh";
                startInfo.ArgumentList.Add(entry);
                return;
            case ".py":
                startInfo.FileName = "python3";
                startInfo.ArgumentList.Add(entry);
                return;
            case ".rb":
                startInfo.FileName = "ruby";
                startInfo.ArgumentList.Add(entry);
                return;
            case ".pl":
                startInfo.FileName = "perl";
                startInfo.ArgumentList.Add(entry);
                return;
            case ".js":
            case ".mjs":
                startInfo.FileName = "node";
                startInfo.ArgumentList.Add(entry);
                return;
        }

        EnsureExecutable(entry);
        startInfo.FileName = entry;
    }

    /// <summary>
    /// 无扩展名入口必须是可执行文件。缺失执行位时给出可操作的错误，而不是让内核返回模糊的 EACCES。
    /// </summary>
    private static void EnsureExecutable(string entry)
    {
        if (OperatingSystem.IsWindows())
            return; // 交叉构建 / 单元测试环境无法读取 Unix 权限位

        var mode = File.GetUnixFileMode(entry);
        const UnixFileMode anyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        if ((mode & anyExecute) == 0)
            throw new InvalidOperationException(
                $"插件入口没有执行权限：{Path.GetFileName(entry)}（请执行 chmod +x {entry}，或在 plugin.json 中设置 interpreter）");
    }

    /// <summary>工作目录限制在插件目录内，避免 manifest 用 ../ 跳出插件目录。</summary>
    private static string ResolveWorkingDirectory(PluginManifest manifest)
    {
        var root = manifest.DirectoryPath;
        if (string.IsNullOrWhiteSpace(manifest.WorkingDirectory))
            return root;

        try
        {
            var rootFull = Path.GetFullPath(root);
            var candidate = Path.GetFullPath(Path.Combine(rootFull, manifest.WorkingDirectory));
            if (string.Equals(candidate, rootFull, StringComparison.OrdinalIgnoreCase))
                return candidate;
            var prefix = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? candidate : rootFull;
        }
        catch
        {
            return root;
        }
    }

    private static string ExpandArgument(string value, PluginManifest manifest)
        => value
            .Replace("${pluginDir}", manifest.DirectoryPath, StringComparison.OrdinalIgnoreCase)
            .Replace("${dataDir}", AppPaths.AppDataDir, StringComparison.OrdinalIgnoreCase)
            .Replace("${appDir}", AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase)
            .Replace("${appExe}", AppPaths.ExePath, StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<PluginComponentSpec>? ParseOutput(string pluginId, string? stdout, int maxBytes)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return null;
        var text = Limit(stdout.Trim(), Math.Max(1024, maxBytes));
        try
        {
            if (text.StartsWith("[", StringComparison.Ordinal))
            {
                return Normalize(pluginId, JsonSerializer.Deserialize<List<PluginComponentSpec>>(text, JsonOptions));
            }
            if (text.StartsWith("{", StringComparison.Ordinal))
            {
                var wrapped = JsonSerializer.Deserialize<PluginOutput>(text, JsonOptions);
                if (wrapped?.Components is not null) return Normalize(pluginId, wrapped.Components);
                var single = JsonSerializer.Deserialize<PluginComponentSpec>(text, JsonOptions);
                return Normalize(pluginId, single is null ? null : new List<PluginComponentSpec> { single });
            }
        }
        catch
        {
            // 兼容“每行一个 JSON 对象”的简单输出；真正的格式错误留给下面逐行解析。
        }

        var result = new List<PluginComponentSpec>();
        foreach (var line in text.Split('\n'))
        {
            var candidate = line.Trim();
            if (candidate.Length == 0) continue;
            try
            {
                var item = JsonSerializer.Deserialize<PluginComponentSpec>(candidate, JsonOptions);
                if (item is not null) result.Add(item);
            }
            catch { }
        }
        return result.Count == 0 ? null : Normalize(pluginId, result);
    }

    private static List<PluginComponentSpec> Normalize(string pluginId, IReadOnlyList<PluginComponentSpec>? source)
    {
        var result = new List<PluginComponentSpec>();
        if (source is null) return result;
        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i];
            item.Id = string.IsNullOrWhiteSpace(item.Id) ? $"component-{i + 1}" : item.Id.Trim();
            if (string.IsNullOrWhiteSpace(item.Text)) continue;
            item.Text = Limit(item.Text.Trim(), 500);
            item.Icon = string.IsNullOrWhiteSpace(item.Icon) ? "\uE8D6" : Limit(item.Icon.Trim(), 32);
            item.ToolTip = Limit(item.ToolTip ?? string.Empty, 1000);
            item.Order = Math.Clamp(item.Order, -10000, 10000);
            result.Add(item);
        }
        return result;
    }

    private static string Limit(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        lock (_gate)
        {
            foreach (var runtime in _runtimes) runtime.Dispose();
            _runtimes.Clear();
            _plugins.Clear();
        }
        _lifetime.Dispose();
    }

    private sealed class PluginRuntime : IDisposable
    {
        public PluginManifest Manifest { get; }
        public System.Threading.Timer? Timer { get; set; }
        public CancellationTokenSource Cancellation { get; } = new();
        public int Running;

        // 健康状态：由 RunAsync 更新，GetHealth 在 _gate 锁内读取
        public DateTime? LastSuccessTime;
        public long LastDurationMs;
        public int FailureCount;
        public int ConsecutiveFailures;
        public bool AutoPaused;
        public string? LastError;

        public PluginRuntime(PluginManifest manifest) => Manifest = manifest;

        public void Dispose()
        {
            Cancellation.Cancel();
            Timer?.Dispose();
            Timer = null;
            Cancellation.Dispose();
        }
    }
}
