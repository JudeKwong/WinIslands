using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace WinIslands.Services;

public enum PluginFieldType
{
    Text,
    TextArea,
    Number,
    Bool,
    Select,
}

public sealed class PluginSettingOption
{
    public string Value { get; init; } = "";
    public string Label { get; init; } = "";
}

public sealed class PluginSettingField
{
    public string Key { get; init; } = "";
    public PluginFieldType Type { get; init; } = PluginFieldType.Text;
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Placeholder { get; init; } = "";
    public string Default { get; init; } = "";
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double? Step { get; init; }
    public IReadOnlyList<PluginSettingOption> Options { get; init; } = Array.Empty<PluginSettingOption>();

    /// <summary>数字字段的提示行，例如 “范围 5–50，步长 5”。</summary>
    public string RangeHint()
    {
        var parts = new List<string>();
        if (Min is double min && Max is double max) parts.Add($"范围 {min:0.##}–{max:0.##}");
        else if (Min is double onlyMin) parts.Add($"不小于 {onlyMin:0.##}");
        else if (Max is double onlyMax) parts.Add($"不大于 {onlyMax:0.##}");
        if (Step is double step && step > 0) parts.Add($"步长 {step:0.##}");
        return string.Join("，", parts);
    }
}

public sealed class PluginSettingsGroup
{
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<PluginSettingField> Fields { get; init; } = Array.Empty<PluginSettingField>();
}

/// <summary>
/// 插件设置界面：插件在 plugin.json 的 <c>settings</c> 里声明分组与字段，宿主用原生控件渲染。
///
/// 支持两种写法：
///   1. 分组式（推荐）：{ "title": "...", "groups": [ { "title": "...", "fields": [ … ] } ] }
///   2. 兼容旧版扁平式：{ "city": { "type": "text", "title": "城市" }, … }
/// 字段类型：text / textarea / number / bool / select（select 需给 options）。
/// </summary>
public sealed class PluginSettingsSchema
{
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<PluginSettingsGroup> Groups { get; init; } = Array.Empty<PluginSettingsGroup>();
    public bool IsEmpty => Groups.All(g => g.Fields.Count == 0);

    public IEnumerable<PluginSettingField> AllFields => Groups.SelectMany(g => g.Fields);

    public static PluginSettingsSchema Parse(JsonElement? element)
    {
        return ParseCore(element, allowFlatMap: true);
    }

    /// <summary>解析 <c>settings</c> 字段；<paramref name="allowFlatMap"/> 为 false 时只认分组式。</summary>
    public static PluginSettingsSchema ParseCore(JsonElement? element, bool allowFlatMap)
    {
        if (element is not JsonElement root || root.ValueKind != JsonValueKind.Object) return new PluginSettingsSchema();

        string title = GetString(root, "title") ?? "";
        string description = GetString(root, "description") ?? "";

        // 分组式
        if (TryGet(root, "groups", out var groupsElement) && groupsElement.ValueKind == JsonValueKind.Array)
        {
            var groups = new List<PluginSettingsGroup>();
            foreach (var groupElement in groupsElement.EnumerateArray())
            {
                if (groupElement.ValueKind != JsonValueKind.Object) continue;
                var fields = ParseFieldArray(groupElement);
                groups.Add(new PluginSettingsGroup
                {
                    Title = GetString(groupElement, "title") ?? "",
                    Description = GetString(groupElement, "description") ?? "",
                    Fields = fields,
                });
            }
            return new PluginSettingsSchema { Title = title, Description = description, Groups = groups };
        }

        // 顶层 fields（等价于一个无标题分组）
        if (TryGet(root, "fields", out var fieldsElement) && fieldsElement.ValueKind == JsonValueKind.Array)
        {
            var fields = ParseFieldArray(root);
            return new PluginSettingsSchema
            {
                Title = title,
                Description = description,
                Groups = new[] { new PluginSettingsGroup { Title = "", Fields = fields } },
            };
        }

        if (!allowFlatMap) return new PluginSettingsSchema { Title = title, Description = description };

        // 旧版扁平映射：{ "key": { "type": ..., "title": ... } }
        var legacy = new List<PluginSettingField>();
        foreach (var prop in root.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object) continue;
            legacy.Add(new PluginSettingField
            {
                Key = prop.Name,
                Type = ParseType(GetString(prop.Value, "type")),
                Title = string.IsNullOrWhiteSpace(GetString(prop.Value, "title")) ? prop.Name : GetString(prop.Value, "title")!,
                Description = GetString(prop.Value, "description") ?? "",
                Default = GetString(prop.Value, "default") ?? "",
            });
        }
        return new PluginSettingsSchema
        {
            Title = title,
            Description = description,
            Groups = legacy.Count == 0
                ? Array.Empty<PluginSettingsGroup>()
                : new[] { new PluginSettingsGroup { Title = "", Fields = legacy } },
        };
    }

    private static IReadOnlyList<PluginSettingField> ParseFieldArray(JsonElement container)
    {
        if (!TryGet(container, "fields", out var array) || array.ValueKind != JsonValueKind.Array)
            return Array.Empty<PluginSettingField>();

        var fields = new List<PluginSettingField>();
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var key = GetString(item, "key");
            if (string.IsNullOrWhiteSpace(key)) continue;

            var options = new List<PluginSettingOption>();
            if (TryGet(item, "options", out var optionsElement) && optionsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var option in optionsElement.EnumerateArray())
                {
                    if (option.ValueKind == JsonValueKind.String)
                    {
                        var value = option.GetString() ?? "";
                        options.Add(new PluginSettingOption { Value = value, Label = value });
                    }
                    else if (option.ValueKind == JsonValueKind.Object)
                    {
                        var value = GetString(option, "value") ?? "";
                        options.Add(new PluginSettingOption
                        {
                            Value = value,
                            Label = GetString(option, "label") ?? value,
                        });
                    }
                }
            }

            var type = ParseType(GetString(item, "type"));
            if (type == PluginFieldType.Select && options.Count == 0) type = PluginFieldType.Text;

            fields.Add(new PluginSettingField
            {
                Key = key!,
                Type = type,
                Title = string.IsNullOrWhiteSpace(GetString(item, "title")) ? key! : GetString(item, "title")!,
                Description = GetString(item, "description") ?? "",
                Placeholder = GetString(item, "placeholder") ?? "",
                Default = GetString(item, "default") ?? "",
                Min = GetNumber(item, "min"),
                Max = GetNumber(item, "max"),
                Step = GetNumber(item, "step"),
                Options = options,
            });
        }
        return fields;
    }

    private static PluginFieldType ParseType(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "bool" or "boolean" => PluginFieldType.Bool,
        "number" or "integer" or "int" or "float" => PluginFieldType.Number,
        "textarea" or "multiline" => PluginFieldType.TextArea,
        "select" or "choice" or "enum" => PluginFieldType.Select,
        _ => PluginFieldType.Text,
    };

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (!TryGet(element, name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "on",
            JsonValueKind.False => "off",
            _ => null,
        };
    }

    private static double? GetNumber(JsonElement element, string name)
    {
        if (!TryGet(element, name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString(), out var parsed)) return parsed;
        return null;
    }
}