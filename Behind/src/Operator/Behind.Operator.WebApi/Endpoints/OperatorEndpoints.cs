using System.Collections.Immutable;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi.Endpoints;

public sealed record OperatorGraphItem(Guid Id, long Version, string Name);

public sealed record OperatorGraphsResponse(PageResponse<OperatorGraphItem> Graphs);

public sealed record OperatorGraphHistoryResponse(Guid Id, long LatestVersion, long ActiveVersion, IReadOnlyList<OperatorGraphItem> Versions);

public sealed record OperatorValidationResponse(bool Valid, IReadOnlyList<string> Errors);

/// <summary>Typed values supplied to a manual execution of a saved graph revision.</summary>
public sealed record OperatorExecuteRequest
{
    public required JsonElement Inputs { get; init; }
}

/// <summary>A safe summary of one executed graph node.</summary>
public sealed record OperatorExecuteOutcomeResponse(
    Guid NodeId,
    string Stage,
    string Status,
    string DiagnosticCode);

/// <summary>A safe summary of a child graph scope.</summary>
public sealed record OperatorExecuteScopeResponse(
    Guid RunId,
    long Version,
    string Status,
    string Stage,
    IReadOnlyList<OperatorExecuteOutcomeResponse> Outcomes);

/// <summary>A safe summary of a persisted manual graph run.</summary>
public sealed record OperatorExecuteResponse(
    Guid RunId,
    long Version,
    Guid GraphId,
    long GraphVersion,
    string Status,
    string Stage,
    string DiagnosticCode,
    IReadOnlyList<OperatorExecuteOutcomeResponse> Outcomes,
    IReadOnlyList<OperatorExecuteScopeResponse> Children);

/// <summary>A non-sensitive machine-readable manual execution error.</summary>
public sealed record OperatorExecutionErrorResponse(string Code);

public sealed record OperatorPortResponse(string Name, string Type, bool Required);

public sealed record OperatorCapabilityResponse(
    string Key, string Version, string NameKey, string Kind, string Stage,
    IReadOnlyList<OperatorPortResponse> Inputs, IReadOnlyList<OperatorPortResponse> Outputs,
    IReadOnlyList<string> RequiredPermissions, bool HasSideEffects, string RetrySafety);

public static class OperatorEndpoints
{
    private static readonly JsonSerializerOptions RequestOptions = CreateRequestOptions();
    private static readonly JsonSerializerOptions ValueOptions = CreateValueOptions();

    [IgnoreETag]
    public static Task<IResult> List(
        HttpContext httpContext,
        IOperatorContext context,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] bool deleted = false) =>
        httpContext.WithDeletionState(authorization, deleted, async state =>
        {
            using var scope = state == DeletionState.Deleted ? context.SoftDelete.IncludeDeleted() : null;
            var query = context.InDeletionState(context.OperatorGraphs, state).LatestOf(context.OperatorGraphs);
            var total = await query.LongCountAsync(httpContext.RequestAborted);
            var flipper = Flipper.Create(page, pageSize, ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize);
            var rows = await flipper.Apply(query.OrderBy(record => EF.Property<Guid>(record, "Key")))
                .AsNoTracking().ToListAsync(httpContext.RequestAborted);
            var items = rows.Select(record => new OperatorGraphItem(
                record.Id.Key, record.Id.Version, record.Content.Graph.Name)).ToList();
            return Results.Ok(new OperatorGraphsResponse(new PageResponse<OperatorGraphItem>(
                total, flipper.Index, flipper.PageCount(total), flipper.Size, items)));
        });

    [IgnoreETag]
    public static async Task<IResult> Get(Guid id, HttpContext httpContext, IOperatorContext context)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var record = await context.InDeletionState(context.OperatorGraphs, DeletionState.Active)
            .OfKey(id).LatestOf(context.OperatorGraphs).AsNoTracking().SingleOrDefaultAsync(httpContext.RequestAborted);
        return record is null ? Results.NotFound() : Results.Ok(record.Content);
    }

    [IgnoreETag]
    public static async Task<IResult> History(Guid id, HttpContext httpContext, IOperatorContext context)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var records = await context.InDeletionState(context.OperatorGraphs, DeletionState.Active)
            .OfKey(id).OrderByDescending(record => EF.Property<long>(record, "Version"))
            .AsNoTracking().ToListAsync(httpContext.RequestAborted);
        if (records.Count == 0)
        {
            return Results.NotFound();
        }

        var active = await context.Context.ActiveVersionsAsync(
            OperatorGraphCommands.ActiveEntityType, [id.ToString()], httpContext.RequestAborted);
        var selected = active.GetValueOrDefault(id.ToString(), records[0].Id.Version);
        if (records.All(record => record.Id.Version != selected))
        {
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
        }
        return Results.Ok(new OperatorGraphHistoryResponse(id, records[0].Id.Version, selected,
            records.Select(record => new OperatorGraphItem(id, record.Id.Version, record.Content.Graph.Name)).ToList()));
    }

    [IgnoreETag]
    public static async Task<IResult> GetVersion(Guid id, long version, HttpContext httpContext, IOperatorContext context)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (id == Guid.Empty || version < 1)
        {
            return Results.BadRequest();
        }
        var record = await context.InDeletionState(context.OperatorGraphs, DeletionState.Active)
            .OfVersion(new VersionedKey<Guid>(id, version)).AsNoTracking().SingleOrDefaultAsync(httpContext.RequestAborted);
        return record is null ? Results.NotFound() : Results.Ok(record.Content);
    }

    [IgnoreETag]
    public static async Task<IResult> ActivateVersion(
        Guid id, long version, HttpContext httpContext, OperatorGraphCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (id == Guid.Empty || version < 1)
        {
            return Results.BadRequest();
        }
        return (await commands.Activate(new VersionedKey<Guid>(id, version), httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> Execute(
        Guid id,
        long version,
        HttpContext httpContext,
        IOperatorContext operatorContext,
        OperatorGraphMaterializer materializer,
        OperatorRunCommands runCommands,
        OperatorDataCommands dataCommands,
        IModuleIdentity identity,
        IAuthorizationService authorization,
        ModuleCatalog modules,
        ModuleAvailability availability,
        IEnumerable<IOperatorNodeExecutor> executors,
        ILogger<OperatorExecutionEngine> logger,
        CancellationToken cancellationToken)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return Results.Unauthorized();
        }

        var callerId = await identity.UserId(httpContext);
        if (callerId is null || callerId == Guid.Empty)
        {
            return Results.Unauthorized();
        }

        if (!await authorization.HoldsGrantAsync(httpContext.User, OperatorModule.WriteGrant))
        {
            return Results.Forbid();
        }

        if (!modules.Modules.Any(module => module.Key == OperatorModule.Descriptor.Key)
            || !availability.IsEnabled(OperatorModule.Descriptor.Key))
        {
            return Results.NotFound();
        }

        if (version < 1)
        {
            return Results.BadRequest(new OperatorExecutionErrorResponse("operator.execution.graphVersion.invalid"));
        }

        if (!httpContext.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        OperatorExecuteRequest request;
        try
        {
            using var json = await JsonDocument.ParseAsync(httpContext.Request.Body, cancellationToken: cancellationToken);
            request = JsonSerializer.Deserialize<OperatorExecuteRequest>(json.RootElement, RequestOptions)
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            return Results.BadRequest(new OperatorExecutionErrorResponse("operator.execution.request.invalid"));
        }

        var graphId = new VersionedKey<Guid>(id, version);
        var graphRecord = await operatorContext.InDeletionState(operatorContext.OperatorGraphs, DeletionState.Active)
            .OfVersion(graphId).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (graphRecord is null)
        {
            return Results.NotFound();
        }

        var snapshotResult = await materializer.Resolve(graphId, cancellationToken);
        if (!snapshotResult.IsValid)
        {
            return Results.BadRequest(new OperatorExecutionErrorResponse("operator.execution.graph.unresolved"));
        }
        var snapshot = snapshotResult.Match(_ => throw new InvalidOperationException(), value => value);
        var document = snapshot.Document;
        var inputResult = ReadInputs(request.Inputs, document.Graph);
        if (!inputResult.IsValid)
        {
            return Results.BadRequest(new OperatorExecutionErrorResponse("operator.execution.inputs.invalid"));
        }

        var executorList = OperatorModuleExecutors.Include(executors, modules, availability, httpContext.RequestServices)
            .Concat(OperatorDatasetExecutor.CreateAll(snapshot, dataCommands))
            .Where(OperatorExecutorAvailability.IsAvailable).ToImmutableArray();
        if (executorList.GroupBy(executor => executor.Capability.Reference).Any(group => group.Count() > 1))
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var resolution = document.Graph.Resolve(
            executorList.Select(executor => executor.Capability),
            OperatorHost.Web,
            document.ChildGraphs);
        if (!resolution.IsValid)
        {
            return Results.BadRequest(new OperatorExecutionErrorResponse("operator.execution.graph.invalid"));
        }

        var plan = resolution.Match(_ => throw new InvalidOperationException(), value => value);
        var runId = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        var context = new OperatorRunContext(
            callerId.Value,
            OperatorTriggerKind.Manual,
            string.IsNullOrWhiteSpace(httpContext.TraceIdentifier)
                ? Guid.NewGuid().ToString("N")
                : httpContext.TraceIdentifier,
            DateTimeOffset.UtcNow);
        var started = OperatorRun.Start(runId, document.Graph, context);
        if (!started.IsValid)
        {
            return Results.BadRequest(new OperatorExecutionErrorResponse("operator.execution.context.invalid"));
        }

        var executionAuthorization = new ManualExecutionAuthorization(
            httpContext, identity, authorization, modules, availability);
        var plannedCapabilities = plan.Scopes
            .SelectMany(scope => scope.Plan.Nodes)
            .Select(node => node.Capability)
            .DistinctBy(capability => capability.Reference);
        foreach (var capability in plannedCapabilities)
        {
            var permission = await executionAuthorization.ValidateAsync(capability, context, cancellationToken);
            if (!permission.IsValid)
            {
                return Results.Forbid();
            }
        }

        var inputValues = inputResult.Match(_ => throw new InvalidOperationException(), value => value);
        var outcome = await OperatorRunExecutor.Execute(
            started.Match(_ => throw new InvalidOperationException(),
                value => value with { EntityRevisions = snapshot.EntityRevisions }),
            document, inputValues, executorList, executionAuthorization, runCommands,
            operatorContext, logger, cancellationToken);
        return outcome.Error.Match(
            () => outcome.Result.Match(
                () => ExecutionFailure("operator.execution.unexpected"),
                result => Results.Ok(ToResponse(result))),
            ExecutionFailure);
    }

    private static IResult ExecutionFailure(string code) =>
        Results.Json(new OperatorExecutionErrorResponse(code), statusCode: StatusCodes.Status500InternalServerError);

    [IgnoreETag]
    public static async Task<IResult> Capabilities(
        IEnumerable<IOperatorNodeExecutor> executors, ModuleCatalog modules,
        ModuleAvailability availability, IAuthorizationService authorization, HttpContext context)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var capabilities = await AvailableCapabilities(
            OperatorModuleExecutors.Include(executors, modules, availability, context.RequestServices),
            modules, availability, authorization, context.User);
        return Results.Ok(capabilities.Select(capability => new OperatorCapabilityResponse(
            capability.Reference.Key, capability.Reference.Version.ToString(), capability.NameKey,
            Token(capability.Kind), Token(capability.Stage),
            capability.Inputs.Select(port => new OperatorPortResponse(port.Name, Token(port.Type), port.Required)).ToList(),
            capability.Outputs.Select(port => new OperatorPortResponse(port.Name, Token(port.Type), port.Required)).ToList(),
            capability.RequiredPermissions, capability.HasSideEffects, Token(capability.RetrySafety))).ToList());
    }

    private static string Token<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private static JsonSerializerOptions CreateRequestOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    private static JsonSerializerOptions CreateValueOptions()
    {
        var options = OperatorGraphDocumentJsonConverterFactory.CreateOptions();
        options.AllowDuplicateProperties = false;
        return options;
    }

    internal static Validation<ImmutableDictionary<string, OperatorValue>> ReadInputs(
        JsonElement element,
        OperatorGraph graph)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.execution.inputs.invalid"));
        }

        var values = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (values.ContainsKey(property.Name))
            {
                return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.execution.inputs.duplicate"));
            }

            var port = graph.Inputs.FirstOrDefault(input => input.Name == property.Name);
            if (port is null)
            {
                return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.execution.inputs.unknown"));
            }

            OperatorValue? decoded;
            try
            {
                decoded = JsonSerializer.Deserialize<OperatorValue>(property.Value, ValueOptions);
            }
            catch (JsonException)
            {
                return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.execution.inputs.value.invalid"));
            }

            Option<OperatorValue> value = decoded is null ? None : Some(decoded);
            if (value.Match(() => true, item => item.Type != port.Type || !IsValidValue(item)))
            {
                return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.execution.inputs.type.invalid"));
            }

            value.ForEach(item => values.Add(property.Name, item));
        }

        if (graph.Inputs.Any(port => port.Required && !values.ContainsKey(port.Name)))
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.execution.inputs.required"));
        }

        return values.ToImmutable();
    }

    private static bool IsValidValue(OperatorValue value) => value switch
    {
        OperatorText text => text.Value is not null,
        OperatorTextList textList => !textList.Values.IsDefault && textList.Values.All(item => item is not null),
        OperatorSecretReference secret => !string.IsNullOrWhiteSpace(secret.Provider)
            && !string.IsNullOrWhiteSpace(secret.Key),
        OperatorList list => !list.Values.IsDefault && list.Values.All(IsValidValue),
        OperatorObject item => item.Values.All(field => !string.IsNullOrWhiteSpace(field.Key) && IsValidValue(field.Value)),
        OperatorNumber or OperatorBoolean or OperatorDate or OperatorTime or OperatorDateTime => true,
        _ => false
    };

    internal static OperatorExecuteResponse ToResponse(OperatorExecutionResult execution) =>
        new(execution.Run.Id.Key, 2, execution.Run.GraphId.Key, execution.Run.GraphId.Version,
            Token(execution.Run.Status), Token(execution.Run.Stage), DiagnosticCode(execution.Run.Diagnostic),
            execution.Run.Outcomes.Select(ToResponse).ToImmutableArray(),
            execution.Children.Select(child => new OperatorExecuteScopeResponse(
                child.Run.Id.Key,
                1,
                Token(child.Run.Status),
                Token(child.Run.Stage),
                child.Run.Outcomes.Select(ToResponse).ToImmutableArray())).ToImmutableArray());

    private static OperatorExecuteOutcomeResponse ToResponse(OperatorNodeOutcome outcome) =>
        new(outcome.NodeId, Token(outcome.Stage), Token(outcome.Status),
            outcome.Diagnostic.Match(() => string.Empty, diagnostic => diagnostic.Code));

    private static string DiagnosticCode(Option<OperatorDiagnostic> diagnostic) =>
        diagnostic.Match(() => string.Empty, value => value.Code);

    internal static async Task<IReadOnlyList<OperatorCapability>> AvailableCapabilities(
        IEnumerable<IOperatorNodeExecutor> executors, ModuleCatalog modules,
        ModuleAvailability availability, IAuthorizationService authorization, ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var result = new List<OperatorCapability>();
        foreach (var executor in executors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!OperatorExecutorAvailability.IsAvailable(executor))
            {
                continue;
            }
            var capability = executor.Capability;
            var separator = capability.Reference.Key.IndexOf('.');
            if (separator <= 0 || !capability.Hosts.Contains(OperatorHost.Web))
            {
                continue;
            }
            var module = capability.Reference.Key[..separator];
            if (!modules.Modules.Any(item => item.Key == module) || !availability.IsEnabled(module))
            {
                continue;
            }
            var allowed = true;
            foreach (var permission in capability.RequiredPermissions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!await authorization.HoldsGrantAsync(user, permission))
                {
                    allowed = false;
                    break;
                }
            }
            if (allowed)
            {
                result.Add(capability);
            }
        }
        return result;
    }

    private sealed class ManualExecutionAuthorization(
        HttpContext httpContext,
        IModuleIdentity identity,
        IAuthorizationService authorization,
        ModuleCatalog modules,
        ModuleAvailability availability) : IOperatorExecutionAuthorization
    {
        public async ValueTask<Validation<ValueTuple>> ValidateAsync(
            OperatorCapability capability,
            OperatorRunContext context,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (httpContext.User.Identity?.IsAuthenticated != true)
            {
                return Invalid<ValueTuple>(Error("operator.execution.authorization.denied"));
            }

            var userId = await identity.UserId(httpContext);
            if (userId is null || userId == Guid.Empty || userId.Value != context.IdentityId
                || !modules.Modules.Any(module => module.Key == OperatorModule.Descriptor.Key)
                || !availability.IsEnabled(OperatorModule.Descriptor.Key)
                || !await authorization.HoldsGrantAsync(httpContext.User, OperatorModule.WriteGrant))
            {
                return Invalid<ValueTuple>(Error("operator.execution.authorization.denied"));
            }

            var separator = capability.Reference.Key.IndexOf('.');
            if (separator <= 0 || !capability.Hosts.Contains(OperatorHost.Web))
            {
                return Invalid<ValueTuple>(Error("operator.execution.capability.unavailable"));
            }

            var moduleKey = capability.Reference.Key[..separator];
            if (!modules.Modules.Any(module => module.Key == moduleKey)
                || !availability.IsEnabled(moduleKey))
            {
                return Invalid<ValueTuple>(Error("operator.execution.module.unavailable"));
            }

            foreach (var permission in capability.RequiredPermissions)
            {
                if (!await authorization.HoldsGrantAsync(httpContext.User, permission))
                {
                    return Invalid<ValueTuple>(Error("operator.execution.authorization.denied"));
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return Valid(new ValueTuple());
        }
    }

    [IgnoreETag]
    public static async Task<IResult> Delete(Guid id, HttpContext context, OperatorGraphCommands commands) =>
        (await commands.Delete(id, context.RequestAborted)).ToNoContentResult();

    [IgnoreETag]
    public static async Task<IResult> Restore(Guid id, HttpContext context, OperatorGraphCommands commands) =>
        (await commands.Restore(id, context.RequestAborted)).ToNoContentResult();

    [IgnoreETag]
    public static async Task<IResult> HardDelete(Guid id, HttpContext context, OperatorGraphCommands commands) =>
        (await commands.HardDelete(id, context.RequestAborted)).ToResult();
}
