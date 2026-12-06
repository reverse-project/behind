using Behind.Common;
using Behind.Common.Modules;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Settings;

public sealed record ConfigurationFileCatalog(DirectoryInfo Root, IReadOnlyList<string> Names)
{
    public IReadOnlyList<string> ModuleKeys { get; init; } = [];

    public IReadOnlyList<ModuleConfigurationField> ModuleConfigurationFields { get; init; } = [];

    public const string BackendFile = "backend.json";
    public const string EmailEditor = "email";
    public const string EmailFile = "email.json";
    public const string LoggingEditor = "logging";
    public const string AppSettingsFile = "appsettings.json";
    public const string FrontendFile = "frontend.json";
    public const string CachingFile = "caching.json";

    public static readonly IReadOnlyList<string> DefaultNames =
    [
        AppSettingsFile,
        BackendFile,
        CachingFile,
        "database.json",
        EmailFile,
        FrontendFile,
        "security.json"
    ];

    private static readonly IReadOnlyDictionary<string, string> Editors =
        new Dictionary<string, string>
        {
            [EmailFile] = EmailEditor,
            [AppSettingsFile] = LoggingEditor
        };

    public static ConfigurationFileCatalog For(string root) => For(root, []);

    public static ConfigurationFileCatalog For(string root, IEnumerable<string> moduleNames) =>
        new(new DirectoryInfo(root), [.. DefaultNames.Concat(moduleNames).Distinct(StringComparer.OrdinalIgnoreCase)]);

    public static ConfigurationFileCatalog For(
        string root, IEnumerable<string> moduleNames, IEnumerable<string> moduleKeys) =>
        For(root, moduleNames) with
        {
            ModuleKeys = [..moduleKeys.Where(key => key != "core").Distinct(StringComparer.Ordinal)]
        };

    public IReadOnlyList<FileInfo> Files =>
    [
        ..Names
            .Select(name => new FileInfo(Path.Combine(Root.FullName, name)))
            .Where(file => file.Exists)
    ];

    public Option<string> EditorOf(FileInfo file) =>
        Editors.TryGetValue(file.Name, out var editor) ? Some(editor) : None;

    public Option<FileInfo> Find(string name) =>
        Files.Find(file => IsNamed(file, name) && EditorOf(file) == None);

    public Option<FileInfo> FindWithEditor(string name, string editor) =>
        Files.Find(file => IsNamed(file, name) && EditorOf(file) == Some(editor));

    private static bool IsNamed(FileInfo file, string name) =>
        string.Equals(file.Name, name, StringComparison.OrdinalIgnoreCase);
}
