using Behind.Common;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Converters;
using Behind.Core.WebApi.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using System.Runtime.ExceptionServices;

namespace Behind.Core.WebApi.Auditing;

public sealed class SettingsAuditFilter(
    ConfigurationFileCatalog catalog,
    IOptions<SecurityConfiguration> security,
    AbstractCoreContext database,
    IAuditActorProvider actors,
    TimeProvider clock) : IEndpointFilter
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    public const string EntityName = "ConfigurationFile";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var (name, paths) = Selection(context);
        var file = catalog.Files.FirstOrDefault(item =>
            string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        if (file is null || security.Value.ReadOnlyConfiguration)
        {
            return await next(context);
        }

        var maxLength = database.Model.FindEntityType(typeof(AuditLogEntry))?
            .FindProperty(nameof(AuditLogEntry.Action))?.GetMaxLength()
            ?? throw new InvalidOperationException("The audit action column must have a maximum length.");
        if (paths.Any(path => ActionSize([path]) > maxLength))
        {
            return Results.BadRequest();
        }

        await Gate.WaitAsync(context.HttpContext.RequestAborted);
        try
        {
            var before = Snapshot(file);
            var actor = await actors.GetCurrentAsync(context.HttpContext.RequestAborted);
            object? result = null;
            ExceptionDispatchInfo? failure = null;
            try
            {
                result = await next(context);
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }

            KeyValuePair<string, string?>[] after;
            try
            {
                after = Snapshot(file);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    "Settings may have changed, but the file could not be inspected for auditing.", exception);
            }
            var changed = paths.Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(path => !Values(before, path).SequenceEqual(Values(after, path)))
                .ToArray();
            if (changed.Length != 0)
            {
                try
                {
                    foreach (var group in Groups(changed, maxLength))
                    {
                        var differences = group.Select(path => new PropertyDifference(path, null, null)).ToArray();
                        database.AddAuditEntry(new AuditLogEntry(EntityName, file.Name,
                            new AuditLogEntry.Updated(differences), clock.GetUtcNow()), actor);
                    }
                    await database.SaveChangesAsync(CancellationToken.None);
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        "Settings were written, but their audit entry could not be saved.", exception);
                }
            }

            failure?.Throw();
            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static (string Name, string[] Paths) Selection(EndpointFilterInvocationContext context)
    {
        var arguments = context.Arguments;
        if (arguments.OfType<ForwardedHeadersSettings>().Any())
        {
            return (ConfigurationFileCatalog.BackendFile,
                ["Backend:ForwardedHeaders:Enabled", "Backend:ForwardedHeaders:KnownForwarders",
                    "Backend:ForwardedHeaders:ForwardLimit"]);
        }
        if (arguments.OfType<EmailSettingsRequest>().Any())
        {
            return (ConfigurationFileCatalog.EmailFile,
                ["Email:Provider", "Email:SmtpServer", "Email:Port", "Email:Ssl:Enabled",
                    "Email:Authentication:Type", "Email:Authentication:Username",
                    "Email:Authentication:Password", "Email:Templates", "Email:From"]);
        }
        if (arguments.OfType<OidcSettings>().Any())
        {
            return (SettingsAction.SecurityFile,
                ["Security:Oidc:TicketLifetime", "Security:Oidc:AuthenticationTimeout",
                    "Security:Oidc:MaxPendingTickets",
                    ..typeof(OidcProviderConfiguration).GetProperties()
                        .Select(property => $"Security:Oidc:Providers:*:{property.Name}"),
                    "Security:Oidc:Providers"]);
        }

        var name = context.HttpContext.Request.RouteValues["file"]?.ToString() ?? string.Empty;
        if (arguments.OfType<SettingsUpdateRequest>().FirstOrDefault() is { } update)
        {
            return (name, [
                ..update.Values?.Keys ?? [],
                ..(string.Equals(name, ConfigurationFileCatalog.AppSettingsFile, StringComparison.OrdinalIgnoreCase)
                    ? new[] { "Serilog:MinimumLevel:Default", "Serilog:MinimumLevel:Override",
                        "OpenTelemetry:ServiceName", "OpenTelemetry:IsEnabled" }
                    : []),
                ..(string.Equals(name, ConfigurationFileCatalog.AppSettingsFile, StringComparison.OrdinalIgnoreCase)
                    ? new[] { "Traces", "Metrics" }.SelectMany(section =>
                        typeof(OpenTelemetryExporterSettingsRequest).GetProperties()
                            .Select(property => $"OpenTelemetry:{section}:{property.Name}"))
                        .Concat(typeof(OpenTelemetryLoggingSettingsRequest).GetProperties()
                            .Select(property => $"OpenTelemetry:Logging:{property.Name}"))
                    : [])]);
        }
        if (arguments.OfType<SettingsActionRequest>().FirstOrDefault() is { } action)
        {
            var selected = SettingsAction.All.FirstOrDefault(item =>
                string.Equals(item.File, name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Path, action.Path, StringComparison.OrdinalIgnoreCase));
            if (selected == SettingsAction.VapidKeys)
            {
                return (name, [selected.Path, "Backend:Notifications:WebPush:PublicKey"]);
            }
            if (selected == SettingsAction.MagicLinkSecret)
            {
                return (name, [selected.Path, "Security:MagicLink:OldSecret"]);
            }
            return (name, selected is null ? [] : [selected.Path]);
        }
        return (name, []);
    }

    private static KeyValuePair<string, string?>[] Snapshot(FileInfo file)
    {
        using var stream = file.OpenRead();
        var configuration = new ConfigurationBuilder().AddJsonStream(stream).Build();
        return [..configuration.AsEnumerable().OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)];
    }

    private static int ActionSize(IEnumerable<string> paths) =>
        AuditLogEntryAuditActionJsonConverter.ToStorageValue(new AuditLogEntry.Updated(
            paths.Select(path => new PropertyDifference(path, null, null)).ToArray())).Length;

    private static IEnumerable<string[]> Groups(IEnumerable<string> paths, int maxLength)
    {
        var group = new List<string>();
        foreach (var path in paths)
        {
            if (group.Count > 0 && ActionSize(group.Append(path)) > maxLength)
            {
                yield return [..group];
                group.Clear();
            }
            group.Add(path);
        }
        if (group.Count > 0)
        {
            yield return [..group];
        }
    }

    private static IEnumerable<KeyValuePair<string, string?>> Values(
        IEnumerable<KeyValuePair<string, string?>> snapshot, string path)
    {
        var parts = path.Split(':');
        return snapshot.Where(pair =>
        {
            var keys = pair.Key.Split(':');
            return keys.Length >= parts.Length && parts.Select((part, index) =>
                part == "*" || string.Equals(part, keys[index], StringComparison.OrdinalIgnoreCase)).All(match => match);
        }).Select(pair =>
        {
            var keys = pair.Key.Split(':');
            var projected = keys.Select((key, index) =>
                index < parts.Length && parts[index] != "*"
                    ? parts[index]
                    : key);
            return KeyValuePair.Create(string.Join(':', projected), pair.Value);
        }).OrderBy(pair => pair.Key, StringComparer.Ordinal);
    }
}
