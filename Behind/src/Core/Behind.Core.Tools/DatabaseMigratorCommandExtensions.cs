using System.CommandLine;
using Behind.Common;
using StringOption = Behind.Common.Option<string>;

namespace Behind.Core.Tools;

public static class DatabaseMigratorCommandExtensions
{
    extension(RootCommand root)
    {
        public RootCommand AddDatabaseMigratorCommand(IDatabaseMigratorCommand migrator)
        {
            var source = new System.CommandLine.Option<string?>("--source")
            {
                Description = "Source ConnectionStrings key"
            };
            var sourceConnectionString = new System.CommandLine.Option<string?>("--source-connection-string")
            {
                Description = "Source connection string (alternative to --source)"
            };
            var sourceProvider = new System.CommandLine.Option<string>("--source-provider")
            {
                Description = "Source provider: Sqlite or Postgres"
            };
            var target = new System.CommandLine.Option<string?>("--target")
            {
                Description = "Target ConnectionStrings key"
            };
            var targetConnectionString = new System.CommandLine.Option<string?>("--target-connection-string")
            {
                Description = "Target connection string (alternative to --target)"
            };
            var targetProvider = new System.CommandLine.Option<string>("--target-provider")
            {
                Description = "Target provider: Sqlite or Postgres"
            };
            var configurationDirectory = new System.CommandLine.Option<string>("--config-directory")
            {
                Description = "Directory containing the application configuration files",
                DefaultValueFactory = _ => Directory.GetCurrentDirectory()
            };
            var command = new Command(
                "database-migrator",
                "Run the scheduled incremental database migrator")
            {
                source,
                sourceConnectionString,
                sourceProvider,
                target,
                targetConnectionString,
                targetProvider,
                configurationDirectory
            };
            command.SetAction(async (arguments, cancellationToken) =>
            {
                var sourceKey = arguments.GetValue(source).ToOption();
                var sourceValue = arguments.GetValue(sourceConnectionString).ToOption();
                var targetKey = arguments.GetValue(target).ToOption();
                var targetValue = arguments.GetValue(targetConnectionString).ToOption();
                if (!HasSingleConnectionValue(sourceKey, sourceValue)
                    || !HasSingleConnectionValue(targetKey, targetValue))
                {
                    Console.Error.WriteLine(
                        "Specify exactly one of --source or --source-connection-string and exactly one of "
                        + "--target or --target-connection-string.");
                    return 2;
                }

                var sourceProviderValue = arguments.GetValue(sourceProvider).ToOption();
                var targetProviderValue = arguments.GetValue(targetProvider).ToOption();
                if (!sourceProviderValue.AsEnumerable().Any(IsProvider)
                    || !targetProviderValue.AsEnumerable().Any(IsProvider))
                {
                    Console.Error.WriteLine("Both providers must be Sqlite or Postgres.");
                    return 2;
                }

                return await migrator.RunAsync(
                    new DatabaseMigratorCommandRequest(
                        sourceKey,
                        sourceValue,
                        sourceProviderValue.AsEnumerable().Single(),
                        targetKey,
                        targetValue,
                        targetProviderValue.AsEnumerable().Single(),
                        arguments.GetRequiredValue(configurationDirectory)),
                    cancellationToken);
            });

            root.Add(command);
            return root;
        }
    }

    private static bool HasSingleConnectionValue(StringOption key, StringOption connectionString)
    {
        var keyValues = key.AsEnumerable().ToArray();
        var connectionStrings = connectionString.AsEnumerable().ToArray();
        return keyValues.All(value => !string.IsNullOrWhiteSpace(value))
            && connectionStrings.All(value => !string.IsNullOrWhiteSpace(value))
            && (keyValues.Length == 1) != (connectionStrings.Length == 1);
    }

    private static bool IsProvider(string provider) =>
        string.Equals(provider, "Sqlite", StringComparison.OrdinalIgnoreCase)
        || string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase);
}
