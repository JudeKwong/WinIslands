using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace WinIslands.Services;

/// <summary>插件在灵动岛紧凑态里声明的一个组件（用于「组件」页的开关与排序）。</summary>
public sealed class PluginSurfaceComponent
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    /// <summary>默认顺序，越小越靠前；用户调整后以用户设置为准。</summary>
    [JsonPropertyName("order")]
    public int Order { get; set; } = 100;

    [JsonPropertyName("show_when_playing")]
    public bool ShowWhenPlaying { get; set; } = true;

    [JsonPropertyName("show_when_idle")]
    public bool ShowWhenIdle { get; set; } = true;
}

/// <summary>插件在展开态里声明的一个页面（用于「页面管理」的开关与排序）。</summary>
public sealed class PluginSurfacePage
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "";

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    [JsonPropertyName("order")]
    public int Order { get; set; } = 100;

    /// <summary>页面上要展示的组件 id（为空时展示该插件的全部组件）。</summary>
    [JsonPropertyName("components")]
    public List<string> Components { get; set; } = new();
}