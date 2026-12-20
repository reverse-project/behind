using System.Data.Common;
using System.Globalization;
using Behind.Common.Database.Modules;
using Behind.Core.Database;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Behind.Core.WebApi;

public sealed class DatabaseMigratorOperation(
    IConfiguration configuration,
    IOptionsMonitor<DatabaseMigratorConfiguration> settings,
    ICoreDatabaseMigrator coreMigrator,
    AbstractVersioningContext versioningContext,
    IEnumerable<IModuleMigrator> moduleMigrators,
    IServiceProvider services,
    IEnumerable<TransferMigrationProvider> transferProviders,
    IEnumerable<TransferModuleMigrationProvider> transferModuleProviders) : IDatabaseMigrationOperation
{
    public const string IncrementalStateTable = "BehindDatabaseMigratorIncrementalState";

    public async Task ExecuteAsync(IProgress<MigrationProgress> progress, bool incremental, CancellationToken cancellationToken)
    {
        var config = settings.CurrentValue;
        if (string.IsNullOrWhiteSpace(config.SourceKey) || string.IsNullOrWhiteSpace(config.TargetKey))
        {
            throw new DatabaseMigrationException("SourceKey and TargetKey are required.");
        }
        if (string.Equals(config.SourceKey, config.TargetKey, StringComparison.Ordinal))
        {
            throw new DatabaseMigrationException("SourceKey and TargetKey must identify different connections.");
        }
        if (incremental && !config.IncrementalEnabled)
        {
            throw new DatabaseMigrationException("Incremental migration is disabled.");
        }
        if (incremental && config.IncrementalMappings.Count == 0)
        {
            throw new DatabaseMigrationException("Incremental migration requires at least one table mapping.");
        }
        if (incremental && config.IncrementalMappings.Any(mapping =>
                string.IsNullOrWhiteSpace(mapping.Table) || string.IsNullOrWhiteSpace(mapping.SequenceColumn)))
        {
            throw new DatabaseMigrationException("Every incremental mapping requires a table and sequence column.");
        }
        if (config.ExcludedMigrationHistories.Any(string.IsNullOrWhiteSpace)
            || config.ExcludedTables.Any(string.IsNullOrWhiteSpace))
        {
            throw new DatabaseMigrationException("Excluded migration histories and tables must have names.");
        }
        if (config.ExcludedMigrationHistories.Any(history =>
                history is "__EFMigrationsHistory" or "__VersioningMigrationsHistory"))
        {
            throw new DatabaseMigrationException("Core and versioning migration histories cannot be excluded.");
        }
        if (incremental && config.IncrementalMappings.Any(mapping =>
                config.ExcludedTables.Contains(mapping.Table, StringComparer.Ordinal)))
        {
            throw new DatabaseMigrationException("An incremental mapping cannot target an excluded table.");
        }

        var targetProviderName = ProviderName(config.TargetProvider);
        var sourceConnectionString = configuration.GetConnectionString(config.SourceKey);
        var targetConnectionString = configuration.GetConnectionString(config.TargetKey);
        if (string.IsNullOrWhiteSpace(sourceConnectionString) || string.IsNullOrWhiteSpace(targetConnectionString))
        {
            throw new DatabaseMigrationException("The configured source or target connection is missing.");
        }

        TransferCoreMigration? transferCore = null;
        TransferCoreMigration? sourceCore = null;
        var transferModules = new List<TransferModuleMigration>();
        var sourceModules = new List<TransferModuleMigration>();
        try
        {
            var selectedCore = coreMigrator;
            var selectedVersioning = versioningContext;
            var selectedModules = moduleMigrators;
            if (!string.Equals(coreMigrator.ProviderName, targetProviderName, StringComparison.Ordinal))
            {
                var provider = transferProviders.SingleOrDefault(candidate => candidate.Name == targetProviderName)
                    ?? throw new DatabaseMigrationException("The configured target migration provider is not registered.");
                transferCore = provider.Create(services, targetConnectionString);
                selectedCore = transferCore.Migrator;
                selectedVersioning = transferCore.Versioning;
                foreach (var module in transferModuleProviders.Where(candidate => candidate.Name == targetProviderName))
                {
                    transferModules.Add(module.Create(services, targetConnectionString));
                }
                selectedModules = transferModules.Select(module => module.Migrator);
            }
            if (config.SourceProvider != config.TargetProvider)
            {
                var sourceProviderName = ProviderName(config.SourceProvider);
                var provider = transferProviders.SingleOrDefault(candidate => candidate.Name == sourceProviderName)
                    ?? throw new DatabaseMigrationException("The configured source migration provider is not registered.");
                sourceCore = provider.Create(services, sourceConnectionString);
                foreach (var module in transferModuleProviders.Where(candidate => candidate.Name == sourceProviderName))
                {
                    sourceModules.Add(module.Create(services, sourceConnectionString));
                }
                if (!selectedModules.Select(module => module.Module)
                    .Where(module => !config.ExcludedMigrationHistories.Contains($"__{module}MigrationsHistory", StringComparer.Ordinal))
                    .ToHashSet(StringComparer.Ordinal)
                    .SetEquals(sourceModules.Select(module => module.Migrator.Module)
                        .Where(module => !config.ExcludedMigrationHistories.Contains($"__{module}MigrationsHistory", StringComparer.Ordinal))))
                {
                    throw new DatabaseMigrationException("Source and target module migration providers do not match.");
                }
            }

            progress.Report(new MigrationProgress(MigrationState.Running, "open-connections", 0));
            await using var source = Open(config.SourceProvider, sourceConnectionString);
            await using var target = Open(config.TargetProvider, targetConnectionString);
            await source.OpenAsync(cancellationToken);
            await target.OpenAsync(cancellationToken);

            progress.Report(new MigrationProgress(MigrationState.Running, "align-migrations", 0));
            await AlignMigrationsAsync(config, source, sourceConnectionString, targetConnectionString, selectedCore,
                selectedModules, sourceCore, sourceModules, cancellationToken);
            await AlignVersioningMigrationsAsync(config, source, targetConnectionString, selectedVersioning,
                sourceCore, cancellationToken);

            progress.Report(new MigrationProgress(MigrationState.Running, incremental ? "incremental-copy" : "full-copy", 0));
            var rowsCopied = incremental
                ? await CopyIncrementalAsync(config, source, target, progress, cancellationToken)
                : await CopyFullAsync(config, source, target, progress, cancellationToken);
            progress.Report(new MigrationProgress(MigrationState.Running, "complete", rowsCopied));
        }
        finally
        {
            foreach (var module in transferModules)
            {
                await module.DisposeAsync();
            }
            foreach (var module in sourceModules)
            {
                await module.DisposeAsync();
            }
            if (transferCore is not null)
            {
                await transferCore.DisposeAsync();
            }
            if (sourceCore is not null)
            {
                await sourceCore.DisposeAsync();
            }
        }
    }

    private async Task AlignMigrationsAsync(
        DatabaseMigratorConfiguration config,
        DbConnection source,
        string sourceConnectionString,
        string targetConnectionString,
        ICoreDatabaseMigrator selectedCore,
        IEnumerable<IModuleMigrator> selectedModules,
        TransferCoreMigration? sourceCore,
        IReadOnlyList<TransferModuleMigration> sourceModules,
        CancellationToken cancellationToken)
    {
        var knownHistories = selectedModules
            .Select(migrator => $"__{migrator.Module}MigrationsHistory")
            .Append("__EFMigrationsHistory")
            .Append("__VersioningMigrationsHistory")
            .ToHashSet(StringComparer.Ordinal);
        foreach (var history in await ReadHistoryTablesAsync(config.SourceProvider, source, cancellationToken))
        {
            if (!knownHistories.Contains(history)
                && !config.ExcludedMigrationHistories.Contains(history, StringComparer.Ordinal))
            {
                throw new DatabaseMigrationException(
                    $"No module migrator is registered for source migration history {history}.");
            }
        }

        await AlignMigrationsAsync(
            config,
            source,
            "__EFMigrationsHistory",
            targetConnectionString,
            sourceCore?.Migrator.MigrationsAsync(sourceConnectionString),
            selectedCore.MigrationsAsync,
            selectedCore.AppliedMigrationsAsync,
            selectedCore.MigrateToAsync,
            cancellationToken);

        foreach (var migrator in selectedModules)
        {
            if (config.ExcludedMigrationHistories.Contains(
                    $"__{migrator.Module}MigrationsHistory", StringComparer.Ordinal))
            {
                continue;
            }

            await AlignMigrationsAsync(
                config,
                source,
                $"__{migrator.Module}MigrationsHistory",
                targetConnectionString,
                sourceModules.SingleOrDefault(module => module.Migrator.Module == migrator.Module)?
                    .Migrator.MigrationsAsync(sourceConnectionString),
                migrator.MigrationsAsync,
                migrator.AppliedMigrationsAsync,
                migrator.MigrateToAsync,
                cancellationToken);
        }
    }

    private static async Task<IReadOnlyList<string>> ReadHistoryTablesAsync(
        DatabaseMigratorProvider provider,
        DbConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = provider == DatabaseMigratorProvider.Sqlite
            ? "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE '__%MigrationsHistory'"
            : "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' "
              + "AND table_type = 'BASE TABLE' AND table_name LIKE '__%MigrationsHistory'";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var histories = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var name = reader.GetString(0);
            if (name.StartsWith("__", StringComparison.Ordinal)
                && name.EndsWith("MigrationsHistory", StringComparison.Ordinal))
            {
                histories.Add(name);
            }
        }

        return histories;
    }

    private async Task AlignVersioningMigrationsAsync(
        DatabaseMigratorConfiguration config,
        DbConnection source,
        string targetConnectionString,
        AbstractVersioningContext selectedVersioning,
        TransferCoreMigration? sourceCore,
        CancellationToken cancellationToken)
    {
        var sourceHistory = await ReadMigrationHistoryAsync(
            config.SourceProvider,
            source,
            "__VersioningMigrationsHistory",
            cancellationToken);
        if (sourceHistory.Count == 0)
        {
            return;
        }

        selectedVersioning.Database.SetConnectionString(targetConnectionString);
        var targetMigrations = selectedVersioning.Database.GetMigrations().ToList();
        var targetHistory = await selectedVersioning.Database.GetAppliedMigrationsAsync(cancellationToken);
        var alignment = PlanAlignment(
                sourceCore?.Versioning.Database.GetMigrations().ToList() ?? sourceHistory,
                sourceHistory,
                targetMigrations,
                targetHistory.ToList(),
                config.MigrationEquivalences,
                sourceCore is not null)
            .AsEnumerable()
            .FirstOrDefault();
        if (alignment is null)
        {
            throw new DatabaseMigrationException(
                "The target versioning migration history cannot be aligned to the source.");
        }

        await selectedVersioning.GetService<IMigrator>()
            .MigrateAsync(alignment.TargetMigration, cancellationToken);
    }

    private static async Task AlignMigrationsAsync(
        DatabaseMigratorConfiguration config,
        DbConnection source,
        string historyTable,
        string targetConnectionString,
        IReadOnlyList<string>? sourceMigrations,
        Func<string, IReadOnlyList<string>> getMigrations,
        Func<string, CancellationToken, Task<IReadOnlyList<string>>> getAppliedMigrations,
        Func<string, string, CancellationToken, Task> migrateTo,
        CancellationToken cancellationToken)
    {
        var sourceHistory = await ReadMigrationHistoryAsync(
            config.SourceProvider,
            source,
            historyTable,
            cancellationToken);
        if (sourceHistory.Count == 0)
        {
            return;
        }

        var targetMigrations = getMigrations(targetConnectionString);
        var targetHistory = await getAppliedMigrations(targetConnectionString, cancellationToken);
        var alignment = PlanAlignment(
                sourceMigrations ?? sourceHistory,
                sourceHistory,
                targetMigrations,
                targetHistory,
                config.MigrationEquivalences,
                sourceMigrations is not null)
            .AsEnumerable()
            .FirstOrDefault();
        if (alignment is null)
        {
            throw new DatabaseMigrationException(
                $"The target migration history for {historyTable} cannot be aligned to the source.");
        }

        await migrateTo(targetConnectionString, alignment.TargetMigration, cancellationToken);
    }

    private static Behind.Common.Option<MigrationAlignment> PlanAlignment(
        IReadOnlyList<string> sourceMigrations,
        IReadOnlyList<string> sourceHistory,
        IReadOnlyList<string> targetMigrations,
        IReadOnlyList<string> targetHistory,
        IReadOnlyDictionary<string, string> equivalents,
        bool differentProviders)
    {
        if (differentProviders && sourceHistory.Count > 0 && targetMigrations.Count > 0
            && sourceMigrations.SequenceEqual(sourceHistory, StringComparer.Ordinal)
            && !targetMigrations.Contains(sourceHistory[^1], StringComparer.Ordinal)
            && !equivalents.ContainsKey(sourceHistory[^1]))
        {
            var latest = new Dictionary<string, string>(equivalents, StringComparer.Ordinal)
            {
                [sourceHistory[^1]] = targetMigrations[^1]
            };
            return MigrationAlignment.Plan(sourceMigrations, sourceHistory, targetMigrations, targetHistory, latest);
        }
        return MigrationAlignment.Plan(sourceMigrations, sourceHistory, targetMigrations, targetHistory, equivalents);
    }

    private static async Task<IReadOnlyList<string>> ReadMigrationHistoryAsync(
        DatabaseMigratorProvider provider,
        DbConnection connection,
        string table,
        CancellationToken cancellationToken)
    {
        await using var exists = connection.CreateCommand();
        AddParameter(exists, provider, "@table", "$table", table);
        exists.CommandText = provider == DatabaseMigratorProvider.Sqlite
            ? "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $table)"
            : "SELECT EXISTS(SELECT 1 FROM information_schema.tables "
              + "WHERE table_schema = 'public' AND table_name = @table)";
        if (!Convert.ToBoolean(await exists.ExecuteScalarAsync(cancellationToken)))
        {
            return [];
        }

        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"MigrationId\" FROM {Quote(provider, table)} ORDER BY \"MigrationId\"";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var migrations = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            migrations.Add(reader.GetString(0));
        }

        return migrations;
    }

    private async Task<long> CopyFullAsync(
        DatabaseMigratorConfiguration config,
        DbConnection source,
        DbConnection target,
        IProgress<MigrationProgress> progress,
        CancellationToken cancellationToken)
    {
        var sourceTables = await ReadTablesAsync(config.SourceProvider, source, cancellationToken);
        var tables = sourceTables
            .Where(table => !config.ExcludedTables.Contains(table, StringComparer.Ordinal))
            .ToList();
        var targetTables = await ReadTablesAsync(config.TargetProvider, target, cancellationToken);
        var targetTableSet = targetTables.ToHashSet(StringComparer.Ordinal);
        var legacyServiceUsers = tables.Contains("ServiceUsers", StringComparer.Ordinal)
            && !sourceTables.Contains("ServiceUserVersions", StringComparer.Ordinal)
            && targetTableSet.Contains("ServiceUserVersions")
            && await IsViewAsync(config.TargetProvider, target, "ServiceUsers", cancellationToken);
        if (legacyServiceUsers)
        {
            if (config.ExcludedTables.Contains("ServiceUserVersions", StringComparer.Ordinal)
                || !tables.Contains("ActiveVersions", StringComparer.Ordinal))
            {
                throw new DatabaseMigrationException(
                    "Legacy service users require ServiceUserVersions and ActiveVersions to be copied.");
            }

            var sourceColumns = await ReadColumnsAsync(config.SourceProvider, source, "ServiceUsers", cancellationToken);
            var targetColumns = await ReadColumnsAsync(config.TargetProvider, target, "ServiceUserVersions", cancellationToken);
            if (!sourceColumns.ToHashSet(StringComparer.Ordinal).SetEquals(
                    ["Id", "Version", "Name", "ApiKeyHash", "Enabled"])
                || !targetColumns.ToHashSet(StringComparer.Ordinal).SetEquals(
                    ["Key", "Version", "Name", "ApiKeyHash", "Enabled"]))
            {
                throw new DatabaseMigrationException(
                    "The legacy service-user schema does not match the supported conversion.");
            }
            tables.Remove("ServiceUsers");
            tables.Add("ServiceUserVersions");
        }

        var tableSet = tables.ToHashSet(StringComparer.Ordinal);
        var columnsByTable = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var targetTypesByTable = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            if (!targetTableSet.Contains(table))
            {
                throw new DatabaseMigrationException($"The target table {table} is missing.");
            }

            if (legacyServiceUsers && table == "ServiceUserVersions")
            {
                continue;
            }

            var columns = await ReadColumnsAsync(config.SourceProvider, source, table, cancellationToken);
            var targetColumns = await ReadColumnsAsync(config.TargetProvider, target, table, cancellationToken);
            if (columns.Except(targetColumns, StringComparer.Ordinal).Any())
            {
                throw new DatabaseMigrationException($"The target table {table} is missing source columns.");
            }
            var sharedColumns = columns.Where(targetColumns.Contains).ToArray();
            if (sharedColumns.Length == 0)
            {
                throw new DatabaseMigrationException(
                    $"The target table {table} has no columns in common with the source.");
            }
            columnsByTable.Add(table, sharedColumns);
            targetTypesByTable.Add(table, await ReadTargetTypesAsync(config, target, table, cancellationToken));
        }

        var dependencies = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var table in targetTables)
        {
            var parents = await ReadReferencedTablesAsync(config.TargetProvider, target, table, cancellationToken);
            if (!tableSet.Contains(table) && parents.Any(tableSet.Contains))
            {
                throw new DatabaseMigrationException(
                    $"Target table {table} is not being copied but references a table being replaced.");
            }
            if (tableSet.Contains(table))
            {
                dependencies.Add(table, parents.Where(tableSet.Contains).ToHashSet(StringComparer.Ordinal));
            }
        }

        var ordered = new List<string>(tables.Count);
        var remaining = tables.ToHashSet(StringComparer.Ordinal);
        while (remaining.Count > 0)
        {
            var ready = tables.Where(table => remaining.Contains(table)
                && !dependencies[table].Any(remaining.Contains)).ToArray();
            if (ready.Length == 0)
            {
                throw new DatabaseMigrationException(
                    "The target tables have circular foreign-key dependencies and cannot be copied safely.");
            }
            foreach (var table in ready)
            {
                remaining.Remove(table);
                ordered.Add(table);
            }
        }

        await using var transaction = await target.BeginTransactionAsync(cancellationToken);
        long copied = 0;
        var legacyVersions = new List<(Guid Id, long Version)>();

        foreach (var table in ordered.AsEnumerable().Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await ExecuteAsync(target, transaction,
                    $"DELETE FROM {Quote(config.TargetProvider, table)}",
                    cancellationToken);
            }
            catch (DbException exception)
            {
                throw new DatabaseMigrationException(
                    $"Failed to clear target table {table}. Check server logs for details.", exception);
            }
        }

        foreach (var table in ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (legacyServiceUsers && table == "ServiceUserVersions")
            {
                copied += await CopyLegacyServiceUsersAsync(
                    config, source, target, transaction, legacyVersions, progress, copied, cancellationToken);
                continue;
            }

            var sharedColumns = columnsByTable[table];
            await using var select = source.CreateCommand();
            select.CommandText =
                $"SELECT {string.Join(", ", sharedColumns.Select(column => Quote(config.SourceProvider, column)))} "
                + $"FROM {Quote(config.SourceProvider, table)}";
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await InsertAsync(config.TargetProvider, target, transaction, table,
                        sharedColumns, targetTypesByTable[table], reader, cancellationToken);
                }
                catch (DbException exception)
                {
                    throw new DatabaseMigrationException(
                        $"Failed to copy table {table}. Check server logs for details.", exception);
                }
                copied++;
                progress.Report(new MigrationProgress(MigrationState.Running, $"copy:{table}", copied));
            }
        }

        if (legacyServiceUsers)
        {
            await EnsureLegacyServiceUserVersionsAsync(
                config.TargetProvider, target, transaction, legacyVersions, cancellationToken);
        }

        try
        {
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbException exception)
        {
            throw new DatabaseMigrationException(
                "Failed to commit the copied tables. Check server logs for details.", exception);
        }
        return copied;
    }

    private static async Task<bool> IsViewAsync(
        DatabaseMigratorProvider provider,
        DbConnection connection,
        string name,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        AddParameter(command, provider, "@name", "$name", name);
        command.CommandText = provider == DatabaseMigratorProvider.Sqlite
            ? "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type = 'view' AND name = $name)"
            : "SELECT EXISTS(SELECT 1 FROM information_schema.views WHERE table_schema = 'public' AND table_name = @name)";
        return Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task<long> CopyLegacyServiceUsersAsync(
        DatabaseMigratorConfiguration config,
        DbConnection source,
        DbConnection target,
        DbTransaction transaction,
        List<(Guid Id, long Version)> versions,
        IProgress<MigrationProgress> progress,
        long alreadyCopied,
        CancellationToken cancellationToken)
    {
        await using var select = source.CreateCommand();
        select.CommandText = "SELECT \"Id\", \"Version\", \"Name\", \"ApiKeyHash\", \"Enabled\" FROM "
            + Quote(config.SourceProvider, "ServiceUsers");
        await using var reader = await select.ExecuteReaderAsync(cancellationToken);
        long copied = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            if (reader.IsDBNull(0) || !Guid.TryParse(reader.GetValue(0).ToString(), out var id)
                || id == Guid.Empty || reader.IsDBNull(1) || reader.IsDBNull(2)
                || reader.IsDBNull(3) || reader.IsDBNull(4))
            {
                throw new DatabaseMigrationException("A legacy service-user record is invalid.");
            }
            var version = Convert.ToInt64(reader.GetValue(1));
            if (version <= 0)
            {
                throw new DatabaseMigrationException("A legacy service-user version is invalid.");
            }

            await using var insert = target.CreateCommand();
            insert.Transaction = transaction;
            var key = config.TargetProvider == DatabaseMigratorProvider.Sqlite
                ? (object)id.ToString().ToUpperInvariant()
                : id;
            var enabled = config.TargetProvider == DatabaseMigratorProvider.Sqlite
                ? (object)Convert.ToInt64(reader.GetValue(4))
                : Convert.ToBoolean(reader.GetValue(4));
            var values = new object[] { key, version, reader.GetValue(2), reader.GetValue(3), enabled };
            var parameters = new List<string>();
            for (var index = 0; index < values.Length; index++)
            {
                parameters.Add(AddParameter(insert, config.TargetProvider, $"@p{index}", $"$p{index}", values[index]).ParameterName);
            }
            insert.CommandText = "INSERT INTO " + Quote(config.TargetProvider, "ServiceUserVersions")
                + " (\"Key\", \"Version\", \"Name\", \"ApiKeyHash\", \"Enabled\") VALUES ("
                + string.Join(", ", parameters) + ")";
            try
            {
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (DbException exception)
            {
                throw new DatabaseMigrationException(
                    "Failed to copy legacy service users. Check server logs for details.", exception);
            }

            versions.Add((id, version));
            copied++;
            progress.Report(new MigrationProgress(MigrationState.Running, "copy:ServiceUsers", alreadyCopied + copied));
        }
        return copied;
    }

    private static async Task EnsureLegacyServiceUserVersionsAsync(
        DatabaseMigratorProvider provider,
        DbConnection target,
        DbTransaction transaction,
        IReadOnlyList<(Guid Id, long Version)> versions,
        CancellationToken cancellationToken)
    {
        var existing = new Dictionary<Guid, (string Key, long Version)>();
        await using (var select = target.CreateCommand())
        {
            select.Transaction = transaction;
            var type = AddParameter(select, provider, "@type", "$type", "ServiceUser");
            select.CommandText = "SELECT \"EntityKey\", \"Version\" FROM " + Quote(provider, "ActiveVersions")
                + $" WHERE \"EntityType\" = {type.ParameterName}";
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var key = reader.GetString(0);
                if (Guid.TryParse(key, out var id)
                    && !existing.TryAdd(id, (key, Convert.ToInt64(reader.GetValue(1)))))
                {
                    throw new DatabaseMigrationException("Duplicate active versions exist for a service user.");
                }
            }
        }

        foreach (var (id, version) in versions)
        {
            if (existing.TryGetValue(id, out var current))
            {
                if (current.Version != version || current.Key != id.ToString())
                {
                    throw new DatabaseMigrationException("A legacy service-user active version or key does not match.");
                }
                continue;
            }

            await using var insert = target.CreateCommand();
            insert.Transaction = transaction;
            var type = AddParameter(insert, provider, "@type", "$type", "ServiceUser");
            var key = AddParameter(insert, provider, "@key", "$key", id.ToString());
            var value = AddParameter(insert, provider, "@version", "$version", version);
            insert.CommandText = "INSERT INTO " + Quote(provider, "ActiveVersions")
                + " (\"EntityType\", \"EntityKey\", \"Version\") VALUES "
                + $"({type.ParameterName}, {key.ParameterName}, {value.ParameterName})";
            try
            {
                await insert.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (DbException exception)
            {
                throw new DatabaseMigrationException(
                    "Failed to initialize service-user versions. Check server logs for details.", exception);
            }
        }
    }

    private static async Task<IReadOnlyList<string>> ReadReferencedTablesAsync(
        DatabaseMigratorProvider provider,
        DbConnection connection,
        string table,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        AddParameter(command, provider, "@table", "$table", table);
        command.CommandText = provider == DatabaseMigratorProvider.Sqlite
            ? "SELECT DISTINCT \"table\" FROM pragma_foreign_key_list($table)"
            : """
              SELECT DISTINCT parent.relname
              FROM pg_catalog.pg_constraint AS fk
              JOIN pg_catalog.pg_class AS child ON child.oid = fk.conrelid
              JOIN pg_catalog.pg_namespace AS child_schema ON child_schema.oid = child.relnamespace
              JOIN pg_catalog.pg_class AS parent ON parent.oid = fk.confrelid
              JOIN pg_catalog.pg_namespace AS parent_schema ON parent_schema.oid = parent.relnamespace
              WHERE fk.contype = 'f' AND child_schema.nspname = 'public'
                AND parent_schema.nspname = 'public' AND child.relname = @table
              """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var parents = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            parents.Add(reader.GetString(0));
        }
        return parents;
    }

    private async Task<long> CopyIncrementalAsync(
        DatabaseMigratorConfiguration config,
        DbConnection source,
        DbConnection target,
        IProgress<MigrationProgress> progress,
        CancellationToken cancellationToken)
    {
        await EnsureIncrementalStateAsync(config.TargetProvider, target, cancellationToken);
        await using var transaction = await target.BeginTransactionAsync(cancellationToken);
        long copied = 0;

        foreach (var mapping in config.IncrementalMappings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(mapping.Table) || string.IsNullOrWhiteSpace(mapping.SequenceColumn))
            {
                continue;
            }

            var lastSequence = await ReadLastSequenceAsync(config, target, transaction, mapping, cancellationToken);
            var columns = await ReadColumnsAsync(config.SourceProvider, source, mapping.Table, cancellationToken);
            var targetColumns = await ReadColumnsAsync(config.TargetProvider, target, mapping.Table, cancellationToken);
            if (columns.Except(targetColumns, StringComparer.Ordinal).Any())
            {
                throw new DatabaseMigrationException($"The target table {mapping.Table} is missing source columns.");
            }
            var targetTypes = await ReadTargetTypesAsync(config, target, mapping.Table, cancellationToken);
            var sharedColumns = columns.Where(targetColumns.Contains).ToArray();
            if (sharedColumns.Length == 0
                || !sharedColumns.Contains(mapping.SequenceColumn, StringComparer.Ordinal))
            {
                throw new DatabaseMigrationException(
                    $"The incremental mapping for {mapping.Table} does not match columns in both databases.");
            }
            if (!long.TryParse(lastSequence, out var sequence))
            {
                throw new DatabaseMigrationException(
                    $"The saved sequence for {mapping.Table} is not a valid integer.");
            }

            await using var select = source.CreateCommand();
            var sequenceParameter = select.CreateParameter();
            sequenceParameter.ParameterName = config.SourceProvider == DatabaseMigratorProvider.Sqlite ? "$sequence" : "@sequence";
            sequenceParameter.Value = sequence;
            select.Parameters.Add(sequenceParameter);
            select.CommandText =
                $"SELECT {string.Join(", ", sharedColumns.Select(column => Quote(config.SourceProvider, column)))} "
                + $"FROM {Quote(config.SourceProvider, mapping.Table)} "
                + $"WHERE {Quote(config.SourceProvider, mapping.SequenceColumn)} > {sequenceParameter.ParameterName} "
                + $"ORDER BY {Quote(config.SourceProvider, mapping.SequenceColumn)}";

            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            var highest = sequence;
            while (await reader.ReadAsync(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                copied += await InsertIgnoringDuplicatesAsync(config.TargetProvider, target, transaction,
                    mapping.Table, sharedColumns, targetTypes, reader, cancellationToken);
                var sequenceIndex = Array.FindIndex(sharedColumns, column =>
                    string.Equals(column, mapping.SequenceColumn, StringComparison.Ordinal));
                if (sequenceIndex >= 0)
                {
                    var value = reader.GetValue(sequenceIndex);
                    if (value is IConvertible && long.TryParse(value.ToString(), out var rowSequence))
                    {
                        highest = Math.Max(highest, rowSequence);
                    }
                }

                progress.Report(new MigrationProgress(MigrationState.Running,
                    $"incremental:{mapping.Table}", copied));
            }

            await WriteLastSequenceAsync(config, target, transaction, mapping, highest, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return copied;
    }

    private async Task EnsureIncrementalStateAsync(
        DatabaseMigratorProvider provider,
        DbConnection target,
        CancellationToken cancellationToken)
    {
        var sql = provider == DatabaseMigratorProvider.Sqlite
            ? $"CREATE TABLE IF NOT EXISTS {Quote(provider, IncrementalStateTable)} "
              + "(\"TableName\" TEXT NOT NULL PRIMARY KEY, \"SequenceColumn\" TEXT NOT NULL, \"LastSequence\" INTEGER NOT NULL)"
            : $"CREATE TABLE IF NOT EXISTS {Quote(provider, IncrementalStateTable)} "
              + "(\"TableName\" text NOT NULL PRIMARY KEY, \"SequenceColumn\" text NOT NULL, \"LastSequence\" bigint NOT NULL)";
        await ExecuteAsync(target, null, sql, cancellationToken);
    }

    private async Task<string> ReadLastSequenceAsync(
        DatabaseMigratorConfiguration config,
        DbConnection target,
        DbTransaction transaction,
        IncrementalMigrationMapping mapping,
        CancellationToken cancellationToken)
    {
        await using var command = target.CreateCommand();
        command.Transaction = transaction;
        var parameter = command.CreateParameter();
        parameter.ParameterName = config.TargetProvider == DatabaseMigratorProvider.Sqlite ? "$table" : "@table";
        parameter.Value = mapping.Table;
        command.Parameters.Add(parameter);
        command.CommandText =
            $"SELECT \"SequenceColumn\", \"LastSequence\" FROM {Quote(config.TargetProvider, IncrementalStateTable)} "
            + $"WHERE \"TableName\" = {parameter.ParameterName}";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return "0";
        }
        if (!string.Equals(reader.GetString(0), mapping.SequenceColumn, StringComparison.Ordinal))
        {
            throw new DatabaseMigrationException(
                $"The saved sequence column for {mapping.Table} differs from the current mapping; reset the checkpoint before continuing.");
        }
        return Convert.ToString(reader.GetValue(1), CultureInfo.InvariantCulture)
            ?? throw new DatabaseMigrationException($"The saved sequence for {mapping.Table} is invalid.");
    }

    private async Task WriteLastSequenceAsync(
        DatabaseMigratorConfiguration config,
        DbConnection target,
        DbTransaction transaction,
        IncrementalMigrationMapping mapping,
        long sequence,
        CancellationToken cancellationToken)
    {
        await using var command = target.CreateCommand();
        command.Transaction = transaction;
        var tableParameter = AddParameter(command, config.TargetProvider, "@table", "$table", mapping.Table);
        var columnParameter = AddParameter(command, config.TargetProvider, "@column", "$column", mapping.SequenceColumn);
        var sequenceParameter = AddParameter(command, config.TargetProvider, "@sequence", "$sequence", sequence);
        var tableName = tableParameter.ParameterName;
        var columnName = columnParameter.ParameterName;
        var sequenceName = sequenceParameter.ParameterName;
        command.CommandText = config.TargetProvider == DatabaseMigratorProvider.Sqlite
            ? $"INSERT INTO {Quote(config.TargetProvider, IncrementalStateTable)} "
              + $"(\"TableName\", \"SequenceColumn\", \"LastSequence\") VALUES ({tableName}, {columnName}, {sequenceName}) "
              + "ON CONFLICT(\"TableName\") DO UPDATE SET \"SequenceColumn\" = excluded.\"SequenceColumn\", "
              + "\"LastSequence\" = excluded.\"LastSequence\""
            : $"INSERT INTO {Quote(config.TargetProvider, IncrementalStateTable)} "
              + $"(\"TableName\", \"SequenceColumn\", \"LastSequence\") VALUES ({tableName}, {columnName}, {sequenceName}) "
              + "ON CONFLICT(\"TableName\") DO UPDATE SET \"SequenceColumn\" = excluded.\"SequenceColumn\", "
              + "\"LastSequence\" = excluded.\"LastSequence\"";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task InsertAsync(
        DatabaseMigratorProvider provider,
        DbConnection target,
        DbTransaction transaction,
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyDictionary<string, string> targetTypes,
        DbDataReader reader,
        CancellationToken cancellationToken)
    {
        await using var command = target.CreateCommand();
        command.Transaction = transaction;
        var values = new List<string>();
        for (var index = 0; index < columns.Count; index++)
        {
            var parameterName = provider == DatabaseMigratorProvider.Sqlite
                ? $"$p{index}"
                : $"@p{index}";
            var parameter = command.CreateParameter();
            parameter.ParameterName = parameterName;
            parameter.Value = TransferValue(reader, index, table, columns[index], targetTypes.GetValueOrDefault(columns[index]));
            command.Parameters.Add(parameter);
            values.Add(parameterName);
        }

        var columnNames = string.Join(", ", columns.Select(column => Quote(provider, column)));
        command.CommandText = $"INSERT INTO {Quote(provider, table)} ({columnNames}) VALUES ({string.Join(", ", values)})";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<int> InsertIgnoringDuplicatesAsync(
        DatabaseMigratorProvider provider,
        DbConnection target,
        DbTransaction transaction,
        string table,
        IReadOnlyList<string> columns,
        IReadOnlyDictionary<string, string> targetTypes,
        DbDataReader reader,
        CancellationToken cancellationToken)
    {
        await using var command = target.CreateCommand();
        command.Transaction = transaction;
        var values = new List<string>();
        for (var index = 0; index < columns.Count; index++)
        {
            var parameterName = provider == DatabaseMigratorProvider.Sqlite
                ? $"$p{index}"
                : $"@p{index}";
            var parameter = command.CreateParameter();
            parameter.ParameterName = parameterName;
            parameter.Value = TransferValue(reader, index, table, columns[index], targetTypes.GetValueOrDefault(columns[index]));
            command.Parameters.Add(parameter);
            values.Add(parameterName);
        }

        var columnNames = string.Join(", ", columns.Select(column => Quote(provider, column)));
        command.CommandText = $"INSERT INTO {Quote(provider, table)} ({columnNames}) VALUES ({string.Join(", ", values)}) "
            + "ON CONFLICT DO NOTHING";
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static object TransferValue(DbDataReader reader, int index, string table, string column, string? targetType)
    {
        if (reader.IsDBNull(index))
        {
            return DBNull.Value;
        }

        var value = reader.GetValue(index);
        if (reader is NpgsqlDataReader postgres && targetType is null
            && postgres.GetDataTypeName(index) == "date")
        {
            return postgres.GetFieldValue<DateOnly>(index);
        }
        return (targetType, value) switch
        {
            ("uuid", string text) => Guid.Parse(text),
            ("boolean", long number) when number is 0 or 1 => number == 1,
            ("boolean", long) => throw new DatabaseMigrationException("A SQLite boolean value must be 0 or 1."),
            ("date", string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            ("bigint", string text) when long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) => number,
            ("bigint", string text) when table == "AuditLogEntries" && column == "Timestamp" =>
                DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.None).UtcTicks,
            _ => value
        };
    }

    private static async Task<IReadOnlyDictionary<string, string>> ReadTargetTypesAsync(
        DatabaseMigratorConfiguration config,
        DbConnection target,
        string table,
        CancellationToken cancellationToken)
    {
        if (config.SourceProvider != DatabaseMigratorProvider.Sqlite
            || config.TargetProvider != DatabaseMigratorProvider.Postgres)
        {
            return new Dictionary<string, string>();
        }

        await using var command = target.CreateCommand();
        AddParameter(command, config.TargetProvider, "@table", "$table", table);
        command.CommandText = "SELECT column_name, data_type FROM information_schema.columns "
            + "WHERE table_schema = 'public' AND table_name = @table";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            types.Add(reader.GetString(0), reader.GetString(1));
        }
        return types;
    }

    private static async Task<IReadOnlyList<string>> ReadTablesAsync(
        DatabaseMigratorProvider provider,
        DbConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = provider == DatabaseMigratorProvider.Sqlite
            ? "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name"
            : "SELECT table_name FROM information_schema.tables "
              + "WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY table_name";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tables = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var table = reader.GetString(0);
            if (!table.Equals("__EFMigrationsHistory", StringComparison.Ordinal)
                && !table.Equals("__EFMigrationsLock", StringComparison.Ordinal)
                && !table.EndsWith("MigrationsHistory", StringComparison.Ordinal)
                && !table.Equals(IncrementalStateTable, StringComparison.Ordinal))
            {
                tables.Add(table);
            }
        }

        return tables;
    }

    private static async Task<IReadOnlyList<string>> ReadColumnsAsync(
        DatabaseMigratorProvider provider,
        DbConnection connection,
        string table,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        var parameterName = provider == DatabaseMigratorProvider.Sqlite ? "$table" : "@table";
        var parameter = command.CreateParameter();
        parameter.ParameterName = parameterName;
        parameter.Value = table;
        command.Parameters.Add(parameter);
        command.CommandText = provider == DatabaseMigratorProvider.Sqlite
            ? "SELECT name FROM pragma_table_info($table)"
            : "SELECT column_name FROM information_schema.columns "
              + "WHERE table_schema = 'public' AND table_name = @table ORDER BY ordinal_position";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var columns = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static DbParameter AddParameter(
        DbCommand command,
        DatabaseMigratorProvider provider,
        string postgresName,
        string sqliteName,
        object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = provider == DatabaseMigratorProvider.Sqlite ? sqliteName : postgresName;
        parameter.Value = value;
        command.Parameters.Add(parameter);
        return parameter;
    }

    private static async Task ExecuteAsync(
        DbConnection connection,
        DbTransaction? transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DbConnection Open(DatabaseMigratorProvider provider, string connectionString) =>
        provider == DatabaseMigratorProvider.Sqlite
            ? new SqliteConnection(connectionString)
            : new NpgsqlConnection(connectionString);

    private static string ProviderName(DatabaseMigratorProvider provider) => provider switch
    {
        DatabaseMigratorProvider.Sqlite => "Microsoft.EntityFrameworkCore.Sqlite",
        DatabaseMigratorProvider.Postgres => "Npgsql.EntityFrameworkCore.PostgreSQL",
        _ => throw new DatabaseMigrationException("The configured database provider is not supported.")
    };

    private static string Quote(DatabaseMigratorProvider provider, string value)
    {
        var identifier = value.Replace("\"", "\"\"", StringComparison.Ordinal);
        return $"\"{identifier}\"";
    }
}
