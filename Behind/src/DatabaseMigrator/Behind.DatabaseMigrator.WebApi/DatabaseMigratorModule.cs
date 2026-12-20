using System.Text.Json;
using Behind.Common.Modules;
using Behind.DatabaseMigrator.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.DatabaseMigrator.WebApi;

public static class DatabaseMigratorModule
{
    public static ModuleDescriptor Descriptor { get; } = new("database-migrator", "Database migrator")
    {
        AdministrationPages =
        [
            new ModuleAdministrationPage(
                "databaseMigrator.title",
                "fa-arrow-right-arrow-left",
                "#/manage/database-migrator",
                "RawDatabase.Manage")
        ],
        Routes =
        [
            new ModuleRoute(
                "#/manage/database-migrator",
                "modules/database-migrator/controllers/databasemigrator")
        ],
        ConfigurationFiles = ["databasemigrator.json"],
        ConfigurationFields =
        [
            Setting(nameof(DatabaseMigratorConfiguration.SourceKey), JsonSerializer.SerializeToElement("SourceConnection"),
                value => value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(value.GetString())) with { ConnectionStringKeys = true },
            Setting(nameof(DatabaseMigratorConfiguration.TargetKey), JsonSerializer.SerializeToElement("TargetConnection"),
                value => value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(value.GetString())) with { ConnectionStringKeys = true },
            Setting(nameof(DatabaseMigratorConfiguration.SourceProvider), JsonSerializer.SerializeToElement("Sqlite"),
                value => value.ValueKind == JsonValueKind.String
                    && Enum.TryParse<DatabaseMigratorProvider>(value.GetString(), out var provider)
                    && Enum.IsDefined(provider)) with { Choices = Some(ProviderChoices) },
            Setting(nameof(DatabaseMigratorConfiguration.TargetProvider), JsonSerializer.SerializeToElement("Sqlite"),
                value => value.ValueKind == JsonValueKind.String
                    && Enum.TryParse<DatabaseMigratorProvider>(value.GetString(), out var provider)
                    && Enum.IsDefined(provider)) with { Choices = Some(ProviderChoices) },
            Setting(nameof(DatabaseMigratorConfiguration.IncrementalEnabled), JsonSerializer.SerializeToElement(false),
                value => value.ValueKind is JsonValueKind.True or JsonValueKind.False),
            Setting(nameof(DatabaseMigratorConfiguration.ExcludedMigrationHistories), JsonSerializer.SerializeToElement(Array.Empty<string>()),
                IsStringArray),
            Setting(nameof(DatabaseMigratorConfiguration.ExcludedTables), JsonSerializer.SerializeToElement(Array.Empty<string>()),
                IsStringArray)
        ],
        Frontend = new ModuleFrontend(typeof(DatabaseMigratorModule).Assembly)
    };

    private static IReadOnlyList<string> ProviderChoices => Enum.GetNames<DatabaseMigratorProvider>();

    private static ModuleConfigurationField Setting(
        string name,
        JsonElement defaultValue,
        Func<JsonElement, bool> accepts) =>
        new("databasemigrator.json", $"{DatabaseMigratorConfiguration.SectionName}:{name}", defaultValue, accepts);

    private static bool IsStringArray(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array
        && value.EnumerateArray().All(item =>
            item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()));
}
