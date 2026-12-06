using System.Data;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Behind.Operator.WebApi;

public sealed record OperatorReportRetentionConfiguration
{
    public int RetentionDays { get; init; }
    public int MaxGroupsPerSweep { get; init; } = 100;
}

public sealed class OperatorReportRetention(
    IOperatorContext context, IOperatorRunStorage storage, OperatorRunCommands commands,
    IModuleCreationOrder ordering)
{
    private sealed record Stored(string State, Guid Key, long Version, Guid GraphKey, long GraphVersion);

    public async Task<int> Purge(DateTimeOffset cutoff, int maxGroups, CancellationToken cancellationToken = default)
    {
        if (maxGroups < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxGroups));
        }

        var candidates = (await Latest(cancellationToken)).Select(Read).ToArray();
        var roots = candidates
            .Where(run => CanPurge(run, candidates))
            .Select(run => run.Id.Key).ToArray();
        var dates = await ordering.CreatedAtAsync<OperatorRunRecord>(roots, cancellationToken);
        var expired = roots.Where(id => dates.TryGetValue(id, out var created) && created is not null && created <= cutoff)
            .OrderBy(id => dates[id]).ThenBy(id => id).Take(maxGroups).ToArray();
        var deleted = 0;
        foreach (var id in expired)
        {
            if (await PurgeGroup(id, cutoff, cancellationToken))
            {
                deleted++;
            }
        }
        return deleted;
    }

    private async Task<bool> PurgeGroup(Guid id, DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        if (context.Context.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("Operator report retention requires its own transaction.");
        }
        await using var transaction = await context.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        try
        {
            var runs = (await Latest(cancellationToken)).Select(Read).ToArray();
            var root = runs.SingleOrDefault(run => run.Id.Key == id && run.Scope is null);
            var dates = await ordering.CreatedAtAsync<OperatorRunRecord>([id], cancellationToken);
            if (root is null || root.Id.Version <= 1 || root.Status == OperatorRunStatus.Running
                || !dates.TryGetValue(id, out var created) || created is null || created > cutoff)
            {
                return false;
            }
            if (!CanPurge(root, runs))
            {
                return false;
            }
            var children = runs.Where(run => run.Scope?.RootRunId == id).ToArray();
            var keys = children.Select(run => run.Id.Key).Append(id).ToArray();
            foreach (var key in keys)
            {
                await commands.Delete(key, cancellationToken);
                if (await commands.HardDelete(key, cancellationToken) != HardDeleteResult.Deleted)
                {
                    throw new InvalidOperationException("A retained Operator run group could not be deleted.");
                }
            }
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch
        {
            context.Context.ChangeTracker.Clear();
            throw;
        }
    }

    private static bool CanPurge(OperatorRun root, OperatorRun[] runs)
    {
        if (root.Scope is not null || root.Id.Version <= 1 || root.Status == OperatorRunStatus.Running)
        {
            return false;
        }
        var children = runs.Where(run => run.Scope?.RootRunId == root.Id.Key).ToArray();
        return children.All(run => run.Status != OperatorRunStatus.Running)
            && children.Select(run => string.Join("/", run.Scope!.InvocationPath)).Distinct().Count() == children.Length;
    }

    private async Task<List<Stored>> Latest(CancellationToken cancellationToken)
    {
        using var deleted = context.SoftDelete.IncludeDeleted();
        return await context.OperatorRuns.LatestOf(context.OperatorRuns)
            .AsNoTracking().Select(row => new Stored(row.State,
                EF.Property<Guid>(row, "Key"), EF.Property<long>(row, "Version"),
                EF.Property<Guid>(row, "GraphKey"), EF.Property<long>(row, "GraphVersion")))
            .ToListAsync(cancellationToken);
    }

    private OperatorRun Read(Stored row) => storage.Read(row.State,
        new VersionedKey<Guid>(row.Key, row.Version), new VersionedKey<Guid>(row.GraphKey, row.GraphVersion));
}

public sealed class OperatorReportRetentionService(
    IServiceScopeFactory scopes, IOptionsMonitor<OperatorReportRetentionConfiguration> options,
    ModuleAvailability availability, TimeProvider clock, ILogger<OperatorReportRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        do
        {
            var settings = options.CurrentValue;
            if (settings.RetentionDays > 0 && availability.IsEnabled(OperatorModule.Descriptor.Key))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var count = await scope.ServiceProvider.GetRequiredService<OperatorReportRetention>()
                        .Purge(clock.GetUtcNow().AddDays(-settings.RetentionDays), settings.MaxGroupsPerSweep, stoppingToken);
                    logger.LogInformation("Purged {Count} expired Operator run groups", count);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Operator report retention failed");
                }
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
