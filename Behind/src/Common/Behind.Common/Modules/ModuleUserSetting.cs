namespace Behind.Common.Modules;

public sealed record ModuleUserSetting(
    string Key,
    string Name,
    string DefaultValue,
    IReadOnlyList<ModuleUserSettingOption> Options);

public sealed record ModuleUserSettingOption(string Value, string Name);
