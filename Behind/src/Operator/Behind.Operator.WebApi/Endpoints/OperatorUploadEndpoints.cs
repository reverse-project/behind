using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.Storage;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi.Endpoints;

public sealed record OperatorUploadSiteResponse(Guid Id, string Name);

public sealed record OperatorUploadMultipartRequest(IFormFileCollection Files, string? Inputs);

public static class OperatorUploadEndpoints
{
    [IgnoreETag]
    public static IResult List(HttpContext http, IOptionsSnapshot<OperatorUploadConfiguration> configuration,
        ILogger<OperatorExecutionEngine> logger)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var configured = ReadConfiguration(() => configuration.Value, logger);
        if (configured.IsNone())
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        var settings = configured.Match(() => throw new InvalidOperationException(), value => value);
        return Results.Ok(settings.Sites.Select(site => new OperatorUploadSiteResponse(site.Id, site.Name)).ToArray());
    }

    [IgnoreETag]
    public static async Task<IResult> Upload(
        Guid id, HttpContext http, IOptionsMonitor<OperatorUploadConfiguration> configuration,
        IOptionsSnapshot<OperatorBuiltInNodeConfiguration> executionSettings,
        IOperatorContext database, OperatorGraphMaterializer materializer, OperatorRunCommands runs,
        OperatorDataCommands data, IModuleFiles files, IModuleIdentity identity,
        IAuthorizationService authorization, IModuleServiceUserAuthorization serviceUsers,
        ModuleCatalog modules, ModuleAvailability availability, IEnumerable<IOperatorNodeExecutor> executors,
        ILogger<OperatorExecutionEngine> logger, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (http.User.Identity?.IsAuthenticated != true || await identity.UserId(http) is not { } caller || caller == Guid.Empty)
        {
            return Results.Unauthorized();
        }
        if (!await authorization.HoldsGrantAsync(http.User, OperatorModule.UploadReadGrant)
            || !await authorization.HoldsGrantAsync(http.User, OperatorModule.UploadWriteGrant))
        {
            return Results.Forbid();
        }
        var configured = ReadConfiguration(() => configuration.CurrentValue, logger);
        if (configured.IsNone())
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        var settings = configured.Match(() => throw new InvalidOperationException(), value => value);
        var site = settings.Sites.SingleOrDefault(item => item.Id == id);
        if (site is null || !availability.IsEnabled(OperatorModule.Descriptor.Key)
            || !modules.Modules.Any(module => module.Key == OperatorModule.Descriptor.Key))
        {
            return Results.NotFound();
        }
        if (!await serviceUsers.HoldsGrants(site.ServiceUserId, [OperatorModule.WriteGrant], cancellationToken))
        {
            return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
        }
        var resolved = await materializer.Resolve(new VersionedKey<Guid>(site.GraphId, site.GraphVersion), cancellationToken);
        if (!resolved.IsValid)
        {
            return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
        }
        var snapshot = resolved.Match(_ => throw new InvalidOperationException(), value => value);
        var graph = snapshot.Document.Graph;
        var filePorts = graph.Inputs.Where(port => port.Name == site.FileInput).ToArray();
        if (filePorts.Length != 1 || filePorts[0].Type != OperatorDataType.TextList)
        {
            return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
        }
        var registered = OperatorModuleExecutors.Include(executors, modules, availability, http.RequestServices)
            .Concat(OperatorDatasetExecutor.CreateAll(snapshot, data))
            .Where(OperatorExecutorAvailability.IsAvailable).ToImmutableArray();
        if (registered.GroupBy(executor => executor.Capability.Reference).Any(group => group.Count() > 1))
        {
            return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
        }
        var resolution = graph.Resolve(registered.Select(item => item.Capability), OperatorHost.Web, snapshot.Document.ChildGraphs);
        if (!resolution.IsValid)
        {
            return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
        }
        var runContext = new OperatorRunContext(site.ServiceUserId, OperatorTriggerKind.ApplicationEvent,
            $"upload:{site.Id:D}:{Guid.NewGuid():N}", DateTimeOffset.UtcNow);
        var executionAuthorization = new OperatorServiceExecutionAuthorization(
            site.ServiceUserId, OperatorTriggerKind.ApplicationEvent, serviceUsers, modules, availability);
        foreach (var capability in resolution.Match(_ => throw new InvalidOperationException(), value => value).Scopes
                     .SelectMany(scope => scope.Plan.Nodes).Select(node => node.Capability)
                     .DistinctBy(capability => capability.Reference))
        {
            if (!(await executionAuthorization.ValidateAsync(capability, runContext, cancellationToken)).IsValid)
            {
                return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
            }
        }
        if (!MediaTypeHeaderValue.TryParse(http.Request.ContentType, out var media)
            || !string.Equals(media.MediaType.Value, "multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(HeaderUtilities.RemoveQuotes(media.Boundary).Value))
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }
        UploadBody body;
        try
        {
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
            {
                bodySize.MaxRequestBodySize = (long)settings.MaximumBatchBytes + settings.MaximumRequestOverheadBytes;
            }
            body = await ReadBody(http.Request, HeaderUtilities.RemoveQuotes(media.Boundary).Value!,
                settings, executionSettings.Value, cancellationToken);
        }
        catch (ContentSizeLimitExceededException)
        {
            return Error("operator.resource.limit", StatusCodes.Status413PayloadTooLarge);
        }
        catch (InvalidDataException)
        {
            return Error("operator.upload.invalid", StatusCodes.Status400BadRequest);
        }
        catch (DecoderFallbackException)
        {
            return Error("operator.upload.invalid", StatusCodes.Status400BadRequest);
        }
        catch (IOException)
        {
            logger.LogWarning("Operator upload request body could not be read");
            return Error("operator.upload.invalid", StatusCodes.Status400BadRequest);
        }
        Validation<ImmutableDictionary<string, OperatorValue>> inputs;
        try
        {
            using var json = JsonDocument.Parse(body.Inputs);
            var inputGraph = graph with
            {
                Inputs = graph.Inputs.Select(port => port.Name == site.FileInput ? port with { Required = false } : port)
                    .ToImmutableArray()
            };
            inputs = OperatorEndpoints.ReadInputs(json.RootElement, inputGraph);
        }
        catch (JsonException)
        {
            return Error("operator.execution.inputs.invalid", StatusCodes.Status400BadRequest);
        }
        if (!inputs.IsValid || inputs.Match(_ => false, value => value.ContainsKey(site.FileInput)))
        {
            return Error("operator.execution.inputs.invalid", StatusCodes.Status400BadRequest);
        }
        var currentConfiguration = ReadConfiguration(() => configuration.CurrentValue, logger);
        if (currentConfiguration.IsNone())
        {
            return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
        }
        var current = currentConfiguration.Match(() => throw new InvalidOperationException(), value => value);
        if (current.Sites.SingleOrDefault(item => item.Id == id) != site
            || body.Files.Length > current.MaximumFilesPerBatch
            || body.Files.Any(file => file.Content.Length > current.MaximumFileBytes)
            || body.Files.Sum(file => (long)file.Content.Length) > current.MaximumBatchBytes)
        {
            return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
        }
        if (!await authorization.HoldsGrantAsync(http.User, OperatorModule.UploadReadGrant)
            || !await authorization.HoldsGrantAsync(http.User, OperatorModule.UploadWriteGrant)
            || await identity.UserId(http) != caller
            || !await serviceUsers.HoldsGrants(site.ServiceUserId, [OperatorModule.WriteGrant], cancellationToken))
        {
            return Results.Forbid();
        }
        foreach (var capability in resolution.Match(_ => throw new InvalidOperationException(), value => value).Scopes
                     .SelectMany(scope => scope.Plan.Nodes).Select(node => node.Capability)
                     .DistinctBy(capability => capability.Reference))
        {
            if (!(await executionAuthorization.ValidateAsync(capability, runContext, cancellationToken)).IsValid)
            {
                return Error("operator.upload.unavailable", StatusCodes.Status503ServiceUnavailable);
            }
        }
        var started = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, runContext)
            .Match(_ => throw new InvalidOperationException("The upload run context is invalid."),
                value => value with { EntityRevisions = snapshot.EntityRevisions });
        var outcome = await OperatorRunExecutor.ExecuteWithUpload(started, snapshot.Document,
            inputs.Match(_ => throw new InvalidOperationException(), value => value), registered, executionAuthorization,
            runs, database, logger, new OperatorRunUpload(files, body.Files, site.FileInput), cancellationToken);
        return outcome.Error.Match(
            () => outcome.Result.Match(
                () => Error("operator.execution.unexpected", StatusCodes.Status500InternalServerError),
                result => Results.Ok(OperatorEndpoints.ToResponse(result))),
            error => Error(error, StatusCodes.Status500InternalServerError));
    }

    private static IResult Error(string code, int status) =>
        Results.Json(new OperatorExecutionErrorResponse(code), statusCode: status);

    private static Option<OperatorUploadConfiguration> ReadConfiguration(
        Func<OperatorUploadConfiguration> read, ILogger<OperatorExecutionEngine> logger)
    {
        try
        {
            var settings = read();
            if (settings.IsValid())
            {
                return Some(settings);
            }
        }
        catch (OptionsValidationException)
        {
            logger.LogError("Operator upload configuration is invalid");
            return None;
        }
        logger.LogError("Operator upload configuration is invalid");
        return None;
    }

    private sealed record UploadBody(ImmutableArray<OperatorRunUploadFile> Files, string Inputs);

    private static async Task<UploadBody> ReadBody(HttpRequest request, string boundary,
        OperatorUploadConfiguration settings, OperatorBuiltInNodeConfiguration execution, CancellationToken cancellationToken)
    {
        var limit = (long)settings.MaximumBatchBytes + settings.MaximumRequestOverheadBytes;
        if (request.ContentLength > limit || boundary.Length > settings.MaximumBoundaryCharacters)
        {
            throw new ContentSizeLimitExceededException();
        }

        using var bounded = new UploadRequestStream(request.Body, limit);
        var reader = new MultipartReader(boundary, bounded, Math.Max(4096, checked(boundary.Length + 8)))
        {
            HeadersLengthLimit = settings.MaximumRequestOverheadBytes,
            BodyLengthLimit = limit
        };
        var files = ImmutableArray.CreateBuilder<OperatorRunUploadFile>();
        var inputs = "{}";
        var hasInputs = false;
        long total = 0;
        MultipartSection? section;
        while ((section = await reader.ReadNextSectionAsync(cancellationToken)) is not null)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                || !string.Equals(disposition.DispositionType.Value, "form-data", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Invalid upload section.");
            }
            var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
            var filename = HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue
                ? disposition.FileNameStar : disposition.FileName).Value;
            if (name == "files" && !string.IsNullOrEmpty(filename))
            {
                if (files.Count >= settings.MaximumFilesPerBatch || files.Count >= execution.MaximumListItems)
                {
                    throw new ContentSizeLimitExceededException();
                }
                if (!MediaTypeHeaderValue.TryParse(section.ContentType, out var contentType)
                    || contentType.MediaType.Value is not { Length: > 0 } type || type.Length > IModuleFiles.MaxContentTypeLength)
                {
                    throw new InvalidDataException("Invalid file content type.");
                }
                var remaining = Math.Min((long)settings.MaximumFileBytes, settings.MaximumBatchBytes - total);
                var bytes = await ReadBytes(section.Body, remaining, cancellationToken);
                total += bytes.Length;
                files.Add(new OperatorRunUploadFile(filename.ToSafeFileName("file", IModuleFiles.MaxFileNameLength), type, bytes));
            }
            else if (name == "inputs" && filename is null && !hasInputs)
            {
                inputs = new UTF8Encoding(false, true).GetString(
                    await ReadBytes(section.Body, execution.MaximumTextCharacters, cancellationToken));
                hasInputs = true;
            }
            else
            {
                throw new InvalidDataException("Invalid upload section.");
            }
        }
        if (files.Count == 0)
        {
            throw new InvalidDataException("At least one file is required.");
        }
        return new UploadBody(files.ToImmutable(), inputs);
    }

    private static async Task<byte[]> ReadBytes(Stream source, long maximum, CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, maximum - output.Length + 1)), cancellationToken);
            if (read == 0)
            {
                return output.ToArray();
            }
            if (output.Length + read > maximum)
            {
                throw new ContentSizeLimitExceededException();
            }
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }
}
