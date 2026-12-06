using System.Text.Json;
using Behind.Common.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Http;
using Behind.Operator.Snowflake;

namespace Behind.Operator.WebApi;

public static class OperatorModule
{
    public const string ReadGrant = "Operator.Read";
    public const string WriteGrant = "Operator.Write";
    public const string DeleteGrant = "Operator.Delete";
    public const string SecretReadGrant = "OperatorFixtureSecrets.Read";
    public const string UploadReadGrant = "OperatorUploads.Read";
    public const string UploadWriteGrant = "OperatorUploads.Write";

    public static ModuleDescriptor Descriptor { get; } = new(OperatorModuleNames.Key, OperatorModuleNames.Name)
    {
        GrantAreas =
        [
            new ModuleGrantArea("Operator", ModuleAudience.Administration),
            new ModuleGrantArea("OperatorFixtureSecrets", ModuleAudience.Administration, [GrantActions.Read]),
            new ModuleGrantArea("OperatorUploads", ModuleAudience.Administration, [GrantActions.Read, GrantActions.Write])
        ],
        AdministrationPages =
        [
            new ModuleAdministrationPage("operator.administration", "fa-robot",
                "#/manage/operator", ReadGrant),
            new ModuleAdministrationPage("operator.uploads.title", "fa-upload",
                "#/manage/operator/uploads", UploadReadGrant)
        ],
        Routes =
        [
            new ModuleRoute("#/manage/operator", "modules/operator/controllers/editor"),
            new ModuleRoute("#/manage/operator/entities", "modules/operator/controllers/entities"),
            new ModuleRoute("#/manage/operator/reports", "modules/operator/controllers/reports"),
            new ModuleRoute("#/manage/operator/uploads", "modules/operator/controllers/uploads")
        ],
        Frontend = new ModuleFrontend(typeof(OperatorModule).Assembly,
            ["modules/operator/styles/operator.css", "modules/operator/styles/reports.css"]),
        ServiceContributions = [OperatorExecutorContribution.For<OperatorSiteVersionExecutor>()],
        ConfigurationFiles = ["operator.json"],
        ConfigurationFields =
        [
            ..Settings("OperatorExecution", new OperatorBuiltInNodeConfiguration()),
            ..Settings("OperatorExecution:Snowflake", new SnowflakeOperatorConfiguration()),
            ..Settings("OperatorSchedule", new OperatorScheduleConfiguration()),
            ..Settings("OperatorReportRetention", new OperatorReportRetentionConfiguration()),
            ..Settings("Operator:Http", new OperatorHttpConfiguration()),
            ..UploadSettings()
        ],
        Database = OperatorDatabase.Module.Database
    };

    private static IEnumerable<ModuleConfigurationField> Settings<T>(string section, T defaults)
    {
        foreach (var property in typeof(T).GetProperties())
        {
            var value = JsonSerializer.SerializeToElement(property.GetValue(defaults), property.PropertyType);
            yield return new ModuleConfigurationField("operator.json", $"{section}:{property.Name}", value,
                input => property.PropertyType == typeof(int) ? input.ValueKind == JsonValueKind.Number && input.TryGetInt32(out _)
                    : property.PropertyType == typeof(long) ? input.ValueKind == JsonValueKind.Number && input.TryGetInt64(out _)
                    : input.ValueKind == value.ValueKind);
        }
    }

    private static IReadOnlyList<ModuleConfigurationField> UploadSettings()
    {
        var defaults = new OperatorUploadConfiguration();
        return
        [
            Limit(nameof(defaults.MaximumFileBytes), defaults.MaximumFileBytes),
            Limit(nameof(defaults.MaximumBatchBytes), defaults.MaximumBatchBytes),
            Limit(nameof(defaults.MaximumFilesPerBatch), defaults.MaximumFilesPerBatch),
            Limit(nameof(defaults.MaximumRequestOverheadBytes), defaults.MaximumRequestOverheadBytes),
            Limit(nameof(defaults.MaximumBoundaryCharacters), defaults.MaximumBoundaryCharacters),
            new ModuleConfigurationField("operator.json", "OperatorUpload:Sites",
                JsonSerializer.SerializeToElement(defaults.Sites), OperatorUploadConfiguration.IsValidSites)
        ];
    }

    private static ModuleConfigurationField Limit(string name, int value) =>
        new("operator.json", $"OperatorUpload:{name}", JsonSerializer.SerializeToElement(value),
            input => input.ValueKind == JsonValueKind.Number && input.TryGetInt32(out var number) && number > 0);
}
