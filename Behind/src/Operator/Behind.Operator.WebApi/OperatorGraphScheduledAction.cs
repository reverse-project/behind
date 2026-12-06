using System.Collections.Immutable;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Behind.Operator.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

public sealed class OperatorGraphScheduledAction(
    IOperatorContext database,
    OperatorRunCommands runs,
    OperatorGraphMaterializer materializer,
    OperatorDataCommands dataCommands,
    IEnumerable<IOperatorNodeExecutor> executors,
    IModuleServiceUserAuthorization serviceUsers,
    IAuthorizationService authorization,
    ModuleCatalog modules,
    ModuleAvailability availability,
    IOptionsMonitor<OperatorScheduleConfiguration> configuration,
    ILogger<OperatorExecutionEngine> logger,
    IServiceProvider services) : IScheduledAction
{
    public ScheduledActionDescriptor Descriptor { get; } = new(
        "operator.graph", "operator.schedule.action",
        [
            new("graph", "operator.schedule.graph", ScheduledActionParameterKind.Choice, true),
            new("inputs", "operator.schedule.inputs", ScheduledActionParameterKind.Text, false) { DefaultValue = "{}" }
        ]);

    public async Task<IReadOnlyList<ScheduledActionOption>> Options(
        ClaimsPrincipal user, string parameter, CancellationToken cancellationToken)
    {
        if (parameter != "graph" || !availability.IsEnabled(OperatorModule.Descriptor.Key)
            || !await authorization.HoldsGrantAsync(user, OperatorModule.ReadGrant))
        {
            return [];
        }

        var pageSize = configuration.CurrentValue.GraphOptionPageSize;
        if (pageSize <= 0)
        {
            throw new InvalidOperationException("Operator schedule graph option page size must be positive.");
        }

        var options = new List<ScheduledActionOption>();
        var offset = 0;
        while (true)
        {
            var page = await database.InDeletionState(database.OperatorGraphs, DeletionState.Active)
                .LatestOf(database.OperatorGraphs)
                .OrderBy(record => EF.Property<Guid>(record, "Key"))
                .Skip(offset).Take(pageSize).AsNoTracking().ToListAsync(cancellationToken);
            var active = await database.Context.ActiveVersionsAsync(OperatorGraphCommands.ActiveEntityType,
                page.Select(record => record.Id.Key.ToString()).ToArray(), cancellationToken);
            foreach (var record in page)
            {
                var selectedVersion = active.GetValueOrDefault(record.Id.Key.ToString(), record.Id.Version);
                var selected = selectedVersion == record.Id.Version
                    ? record
                    : await database.InDeletionState(database.OperatorGraphs, DeletionState.Active)
                        .OfVersion(new VersionedKey<Guid>(record.Id.Key, selectedVersion))
                        .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
                if (selected is null)
                {
                    throw new InvalidOperationException("The active Operator graph revision is missing.");
                }
                options.Add(new ScheduledActionOption(Format(selected.Id), $"{selected.Content.Graph.Name} ({selected.Id.Version})"));
            }
            if (page.Count < pageSize)
            {
                return options;
            }
            offset = checked(offset + page.Count);
        }
    }

    public async Task<Option<string>> Validate(
        ClaimsPrincipal user, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        if (!modules.Modules.Any(module => module.Key == OperatorModule.Descriptor.Key)
            || !availability.IsEnabled(OperatorModule.Descriptor.Key)
            || !await authorization.HoldsGrantAsync(user, OperatorModule.WriteGrant)
            || !await authorization.HoldsGrantAsync(user, OperatorModule.ReadGrant))
        {
            return Some("operator-schedule-forbidden");
        }
        var selected = await Load(parameters, cancellationToken);
        if (selected.IsNone())
        {
            return Some("operator-schedule-invalid");
        }
        var snapshot = selected.Match(() => throw new InvalidOperationException(), value => value);
        var document = snapshot.Document;
        if (!Inputs(parameters, document.Graph).IsValid)
        {
            return Some("operator-schedule-invalid");
        }

        var available = await OperatorEndpoints.AvailableCapabilities(
            OperatorModuleExecutors.Include(executors, modules, availability, services)
                .Concat(OperatorDatasetExecutor.CreateAll(snapshot, dataCommands)), modules, availability, authorization, user);
        var resolution = document.Graph.Resolve(available, OperatorHost.Web, document.ChildGraphs);
        if (!resolution.IsValid || !TryServiceUser(out var serviceUser))
        {
            return Some("operator-schedule-unavailable");
        }
        var grants = resolution.Match(_ => throw new InvalidOperationException(), value => value).Scopes
            .SelectMany(scope => scope.Plan.Nodes)
            .SelectMany(node => node.Capability.RequiredPermissions)
            .Append(OperatorModule.WriteGrant)
            .Distinct(StringComparer.Ordinal).ToArray();
        return await serviceUsers.HoldsGrants(serviceUser, grants, cancellationToken)
            ? None
            : Some("operator-schedule-unavailable");
    }

    public async Task<ScheduledActionResult> Run(
        ScheduledActionInvocation invocation, CancellationToken cancellationToken)
    {
        try
        {
            return await RunCore(invocation, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError("Scheduled Operator graph failed for schedule {ScheduleId}", invocation.ScheduleId);
            return Failure("The scheduled Operator graph could not be executed.");
        }
    }

    private async Task<ScheduledActionResult> RunCore(
        ScheduledActionInvocation invocation, CancellationToken cancellationToken)
    {
        var selected = await Load(invocation.Parameters, cancellationToken);
        if (selected.IsNone() || !TryServiceUser(out var serviceUser)
            || !modules.Modules.Any(module => module.Key == OperatorModule.Descriptor.Key)
            || !availability.IsEnabled(OperatorModule.Descriptor.Key)
            || !await serviceUsers.HoldsGrants(serviceUser, [OperatorModule.WriteGrant], cancellationToken))
        {
            return Failure("The scheduled Operator graph or service account is unavailable.");
        }

        var snapshot = selected.Match(() => throw new InvalidOperationException(), value => value);
        var document = snapshot.Document;
        var inputs = Inputs(invocation.Parameters, document.Graph);
        if (!inputs.IsValid)
        {
            return Failure("The scheduled Operator graph inputs are invalid.");
        }

        var registered = OperatorModuleExecutors.Include(executors, modules, availability, services)
            .Concat(OperatorDatasetExecutor.CreateAll(snapshot, dataCommands))
            .Where(OperatorExecutorAvailability.IsAvailable).ToImmutableArray();
        var resolved = document.Graph.Resolve(registered.Select(item => item.Capability), OperatorHost.Web, document.ChildGraphs);
        if (!resolved.IsValid)
        {
            return Failure("The scheduled Operator graph is invalid or its capabilities are unavailable.");
        }
        var executionAuthorization = new OperatorServiceExecutionAuthorization(
            serviceUser, OperatorTriggerKind.Schedule, serviceUsers, modules, availability);
        var context = new OperatorRunContext(serviceUser, OperatorTriggerKind.Schedule,
            $"{invocation.ScheduleId:D}:{invocation.ScheduledFor.ToUniversalTime():O}", invocation.ScheduledFor);
        foreach (var capability in resolved.Match(_ => throw new InvalidOperationException(), value => value).Scopes
                     .SelectMany(scope => scope.Plan.Nodes).Select(node => node.Capability)
                     .DistinctBy(capability => capability.Reference))
        {
            if (!(await executionAuthorization.ValidateAsync(capability, context, cancellationToken)).IsValid)
            {
                return Failure("The scheduled Operator service account is not authorized.");
            }
        }

        var started = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), document.Graph, context);
        if (!started.IsValid)
        {
            return Failure("The scheduled Operator run could not be started.");
        }
        var outcome = await OperatorRunExecutor.Execute(
            started.Match(_ => throw new InvalidOperationException(),
                value => value with { EntityRevisions = snapshot.EntityRevisions }), document,
            inputs.Match(_ => throw new InvalidOperationException(), value => value), registered,
            executionAuthorization, runs, database, logger, cancellationToken);
        return outcome.Result.Match(
            () => Failure("The scheduled Operator run could not be persisted."),
            result => new ScheduledActionResult(result.Run.Status == OperatorRunStatus.Succeeded,
                $"Operator run {result.Run.Id.Key:D} finished with status {result.Run.Status}.", None));
    }

    private bool TryServiceUser(out Guid id) =>
        Guid.TryParse(configuration.CurrentValue.ServiceUserId, out id) && id != Guid.Empty;

    private async Task<Option<OperatorResolvedGraph>> Load(
        IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        if (!parameters.TryGetValue("graph", out var value) || !TryParse(value, out var graph))
        {
            return None;
        }
        var resolved = await materializer.Resolve(graph, cancellationToken);
        return resolved.Match(
            _ => None,
            value => Some(value));
    }

    private static Validation<ImmutableDictionary<string, OperatorValue>> Inputs(
        IReadOnlyDictionary<string, string> parameters, OperatorGraph graph)
    {
        try
        {
            using var json = JsonDocument.Parse(parameters.GetValueOrDefault("inputs", "{}"));
            return OperatorEndpoints.ReadInputs(json.RootElement, graph);
        }
        catch (JsonException)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.execution.inputs.invalid"));
        }
    }

    private static string Format(VersionedKey<Guid> id) =>
        $"{id.Key:D}@{id.Version.ToString(CultureInfo.InvariantCulture)}";

    private static bool TryParse(string value, out VersionedKey<Guid> id)
    {
        var parts = value.Split('@');
        if (parts.Length == 2 && Guid.TryParse(parts[0], out var key) && key != Guid.Empty
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var version) && version > 0)
        {
            id = new VersionedKey<Guid>(key, version);
            return true;
        }
        id = default!;
        return false;
    }

    private static ScheduledActionResult Failure(string summary) => new(false, summary, None);

}
