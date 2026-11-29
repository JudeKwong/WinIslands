using WinIslands.Services;

namespace WinIslands.Tests;

public sealed class PluginServiceTests
{
    [Fact]
    public void ParseOutput_SingleComponent()
    {
        var result = PluginService.ParseOutput("demo.plugin", "{\"id\":\"clock\",\"text\":\"10:24\",\"icon\":\"\\uE823\",\"order\":3,\"progress\":0.5,\"color\":\"#FF6C5CE7\",\"click_action\":\"url\",\"click_value\":\"https://example.com\"}", 4096);
        Assert.NotNull(result);
        Assert.Single(result!);
        Assert.Equal("clock", result![0].Id);
        Assert.Equal("10:24", result[0].Text);
        Assert.Equal(3, result[0].Order);
        Assert.Equal(0.5, result[0].Progress);
        Assert.Equal("#FF6C5CE7", result[0].Color);
        Assert.Equal("url", result[0].ClickAction);
        Assert.Equal("https://example.com", result[0].ClickValue);
    }

    [Fact]
    public void ParseOutput_WrappedComponentArray()
    {
        var result = PluginService.ParseOutput("demo.plugin", "{\"components\":[{\"id\":\"a\",\"text\":\"A\"},{\"id\":\"b\",\"text\":\"B\"}]}", 4096);
        Assert.NotNull(result);
        Assert.Equal(2, result!.Count);
        Assert.Equal("A", result[0].Text);
        Assert.Equal("B", result[1].Text);
    }

    [Fact]
    public void ParseOutput_InvalidJsonReturnsNull()
    {
        Assert.Null(PluginService.ParseOutput("demo.plugin", "not-json", 4096));
    }

    [Theory]
    [InlineData("run.ps1", true)]
    [InlineData("tool.exe", true)]
    [InlineData("run.cmd", true)]
    [InlineData("plugin.dll", false)]
    public void IsSupportedEntry_WindowsModel(string path, bool expected)
        => Assert.Equal(expected, PluginService.IsSupportedEntry(path, PluginService.PluginHostPlatform.Windows, null));

    [Theory]
    [InlineData("run.sh", true)]
    [InlineData("run.command", true)]
    [InlineData("run.zsh", true)]
    [InlineData("run.bash", true)]
    [InlineData("status.py", true)]
    [InlineData("status.js", true)]
    [InlineData("winislands-status", true)]
    [InlineData("tool.exe", false)]
    [InlineData("run.ps1", false)]
    [InlineData("notes.txt", false)]
    public void IsSupportedEntry_MacOSModel(string path, bool expected)
        => Assert.Equal(expected, PluginService.IsSupportedEntry(path, PluginService.PluginHostPlatform.MacOS, null));

    [Theory]
    [InlineData("main.txt", "python3", true)]
    [InlineData("main.txt", "", false)]
    public void IsSupportedEntry_InterpreterAllowsTextEntry(string path, string interpreter, bool expected)
        => Assert.Equal(expected, PluginService.IsSupportedEntry(path, PluginService.PluginHostPlatform.MacOS, interpreter));

    [Fact]
    public void BuildStartInfo_MacOS_RunsShellScriptThroughBinSh()
    {
        using var dir = new TempPluginDir("run.sh", "#!/bin/sh\necho '{}'\n");
        var manifest = dir.Manifest("run.sh");

        var info = PluginService.BuildStartInfo(manifest, PluginService.PluginHostPlatform.MacOS);

        Assert.Equal("/bin/sh", info.FileName);
        Assert.Equal(new[] { dir.EntryPath("run.sh") }, info.ArgumentList);
        Assert.Equal("macos", info.Environment["WINISLANDS_PLUGIN_OS"]);
        Assert.Equal(dir.Root, info.Environment["WINISLANDS_PLUGIN_DIR"]);
    }

    [Fact]
    public void BuildStartInfo_MacOS_UsesExplicitInterpreter()
    {
        using var dir = new TempPluginDir("status.txt", "print('{}')\n");
        var manifest = dir.Manifest("status.txt", interpreter: "python3");

        var info = PluginService.BuildStartInfo(manifest, PluginService.PluginHostPlatform.MacOS);

        Assert.Equal("python3", info.FileName);
        Assert.Equal(new[] { dir.EntryPath("status.txt") }, info.ArgumentList);
    }

    [Fact]
    public void BuildStartInfo_MacOS_DoesNotUseWindowsHosts()
    {
        using var dir = new TempPluginDir("run.ps1", "Write-Output '{}'");
        var manifest = dir.Manifest("run.ps1", "pwsh");

        // Windows-only entries are rejected at load time, but the launcher must also stay platform-correct.
        var info = PluginService.BuildStartInfo(manifest, PluginService.PluginHostPlatform.MacOS);

        Assert.NotEqual("powershell.exe", info.FileName);
        Assert.DoesNotContain("powershell", info.FileName, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildStartInfo_Windows_KeepsPowerShellHost()
    {
        using var dir = new TempPluginDir("run.ps1", "Write-Output '{}'");
        var manifest = dir.Manifest("run.ps1");

        var info = PluginService.BuildStartInfo(manifest, PluginService.PluginHostPlatform.Windows);

        Assert.Equal("powershell.exe", info.FileName);
        Assert.Contains("-File", info.ArgumentList);
    }

    private sealed class TempPluginDir : IDisposable
    {
        public string Root { get; }
        private readonly string _entry;

        public TempPluginDir(string entryName, string content)
        {
            Root = Path.Combine(Path.GetTempPath(), "winislands-plugin-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            _entry = entryName;
            File.WriteAllText(Path.Combine(Root, entryName), content);
        }

        public string EntryPath(string name) => Path.Combine(Root, name);

        public PluginManifest Manifest(string entry, string interpreter = "")
            => new()
            {
                Id = "test.plugin",
                Name = "Test",
                Entry = entry,
                Interpreter = interpreter,
                DirectoryPath = Root,
                ManifestPath = Path.Combine(Root, "plugin.json"),
            };

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch { }
        }
    }
}
