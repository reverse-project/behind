using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Logging;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.MagicLinks;
using Behind.Core.WebApi.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public sealed class SettingsEndpoints
{
    public static async Task<IResult> Get(
        ConfigurationFileCatalog catalog,
        LocaleCatalog locales,
        IOptions<SecurityConfiguration> security,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var available = await locales.ListAsync(cancellationToken);
        var connectionKeys = configuration.GetSection("ConnectionStrings").GetChildren()
            .Where(connection => !string.IsNullOrWhiteSpace(connection.Value))
            .Select(connection => connection.Key)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var files = await Task.WhenAll(
            catalog.Files.Select(file => catalog.EditorOf(file).Match(
                () => file.ToSettingsFile(available, catalog.ModuleKeys, cancellationToken, catalog.ModuleConfigurationFields, connectionKeys),
                async editor => editor == ConfigurationFileCatalog.LoggingEditor
                    ? (await file.ToSettingsFile(available, catalog.ModuleKeys, cancellationToken, catalog.ModuleConfigurationFields, connectionKeys)) with { Editor = editor }
                    : new SettingsFileResponse(file.Name, [], editor))));

        return Results.Json(new SettingsResponse(security.Value.ReadOnlyConfiguration, files));
    }

    public static Task<IResult> Update(
        string file,
        SettingsUpdateRequest request,
        ConfigurationFileCatalog catalog,
        LocaleCatalog locales,
        IOptions<SecurityConfiguration> security,
        ILogger<SettingsEndpoints> logger,
        CancellationToken cancellationToken,
        IConfiguration? configuration = null)
    {
        var target = catalog.Find(file);
        if (target == None)
        {
            return catalog.FindWithEditor(file, ConfigurationFileCatalog.LoggingEditor).Match(
                () => Task.FromResult<IResult>(Results.NotFound()),
                appSettings => Modify(
                    Some(appSettings),
                    security,
                    logger,
                    targetFile => UpdateAppSettings(targetFile, request, logger, cancellationToken)));
        }

        if (request.Logging is not null || request.OpenTelemetry is not null)
        {
            return Task.FromResult<IResult>(Results.BadRequest());
        }

        return Modify(
            target,
            security,
            logger,
            async configurationFile =>
            {
                var root = await configurationFile.ReadJsonAsync(cancellationToken);
                var changes = root.PlanChanges(configurationFile.Name, request.Values, catalog.ModuleKeys, catalog.ModuleConfigurationFields);

                return await changes.Match(
                    () => Task.FromResult<IResult>(Results.BadRequest()),
                    async planned =>
                    {
                        if (!await planned.HasKnownLocale(configurationFile.Name, locales, cancellationToken))
                        {
                            return Results.BadRequest();
                        }

                        if (string.Equals(configurationFile.Name, ConfigurationFileCatalog.BackendFile, StringComparison.OrdinalIgnoreCase)
                            && !HasValidNotificationPageSize(root, planned))
                        {
                            return Results.BadRequest();
                        }

                        ResilientJsonConfigurationProvider[] providers = [];
                        if (planned.Keys.Any(path => path.StartsWith("Backend:Modules:", StringComparison.OrdinalIgnoreCase))
                            && configuration is not null)
                        {
                            var root = configuration as IConfigurationRoot
                                ?? throw new InvalidOperationException("Configuration cannot be reloaded.");
                            providers = [..root.Providers.OfType<ResilientJsonConfigurationProvider>()
                                .Where(provider => provider.IsFor(configurationFile))];
                            if (providers.Length == 0)
                            {
                                throw new InvalidOperationException("The backend configuration file has no reloadable provider.");
                            }
                        }

                        await configurationFile.SetJsonNodesAsync(planned, cancellationToken);
                        foreach (var provider in providers)
                        {
                            provider.Load();
                        }

                        logger.LogInformation(
                            "Settings of {File} changed: {Paths}",
                            () => [configurationFile.Name, string.Join(", ", planned.Keys)]);

                        return Results.NoContent();
                    });
            });
    }

    private static bool HasValidNotificationPageSize(
        JsonObject root,
        IReadOnlyDictionary<string, JsonNode?> changes)
    {
        var defaults = new NotificationsConfiguration();
        var pageSize = PlannedInteger("Backend:Notifications:PageSize", defaults.PageSize);
        var maxPageSize = PlannedInteger("Backend:Notifications:MaxPageSize", defaults.MaxPageSize);

        return pageSize.Match(
            () => false,
            page => maxPageSize.Match(
                () => false,
                max => NotificationsConfiguration.IsValidPageSize(page, max)));

        Option<int> PlannedInteger(string path, int fallback)
        {
            var value = changes.FirstOrDefault(pair =>
                string.Equals(pair.Key, path, StringComparison.OrdinalIgnoreCase)).Value.ToOption()
                .OrElse(() => KnownSettings.FindNode(root, path));
            return value.Match(
                () => Some(fallback),
                node => node is JsonValue scalar && scalar.TryGetValue<int>(out var result)
                    ? Some(result)
                    : None);
        }
    }

    private static async Task<IResult> UpdateAppSettings(
        FileInfo target,
        SettingsUpdateRequest request,
        ILogger<SettingsEndpoints> logger,
        CancellationToken cancellationToken)
    {
        if (request.Values is null
            || request.Values.Keys.Any(KnownSettings.IsManagedAppSettingsPath)
            || request.Logging is null
            || request.OpenTelemetry is null)
        {
            return Results.BadRequest();
        }

        var logging = request.Logging.ToConfiguration();
        var openTelemetry = request.OpenTelemetry.ToNormalizedRequest();
        var changes = (await target.ReadJsonAsync(cancellationToken)).PlanChanges(target.Name, request.Values);

        return await logging.Match(
            () => Task.FromResult<IResult>(Results.BadRequest()),
            async minimumLevel => await openTelemetry.Match(
                () => Task.FromResult<IResult>(Results.BadRequest()),
                async configuration => await changes.Match(
                () => Task.FromResult<IResult>(Results.BadRequest()),
                async planned =>
                {
                    await target.WriteAppSettingsAsync(minimumLevel, configuration, cancellationToken, planned);

                    logger.LogInformation("App settings of {File} changed", () => [target.Name]);

                    return Results.NoContent();
                })));
    }

    public static Task<IResult> Generate(
        string file,
        SettingsActionRequest request,
        ConfigurationFileCatalog catalog,
        IOptions<SecurityConfiguration> security,
        ILogger<SettingsEndpoints> logger,
        CancellationToken cancellationToken) =>
        Modify(
            catalog.Find(file),
            security,
            logger,
            target => target.Name
                .FindAction(request.Path, SettingsActionKind.Generate)
                .Match(
                    () => Task.FromResult<IResult>(Results.BadRequest()),
                    action => GenerateSecret(target, action, logger, cancellationToken)));

    public static Task<IResult> Rotate(
        string file,
        SettingsActionRequest request,
        ConfigurationFileCatalog catalog,
        IOptions<SecurityConfiguration> security,
        MagicLinkSecretRotator rotator,
        ILogger<SettingsEndpoints> logger,
        CancellationToken cancellationToken) =>
        Modify(
            catalog.Find(file),
            security,
            logger,
            target => target.Name
                .FindAction(request.Path, SettingsActionKind.Rotate)
                .Match(
                    () => Task.FromResult<IResult>(Results.BadRequest()),
                    async action =>
                    {
                        var root = await target.ReadJsonAsync(cancellationToken);
                        var secret = KnownSettings.FindNode(root, action.Path);
                        var missing = secret.Match(
                            () => true,
                            node => node is System.Text.Json.Nodes.JsonValue value
                                && value.TryGetValue<string>(out var text) && string.IsNullOrWhiteSpace(text));
                        if (!await rotator.RotateNowAsync(cancellationToken,
                            missing ? generated => ReadInitialMagicLink(target, action.Path, generated) : null))
                        {
                            return Results.NotFound();
                        }

                        logger.LogInformation("Setting {Path} of {File} rotated", () => [action.Path, target.Name]);

                        return Results.Json(new SettingsActionResponse(action.Path, null));
                    }));

    private static MagicLinkSettings ReadInitialMagicLink(FileInfo target, string path, Uuid secret)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(target.FullName);
        configuration.AddInMemoryCollection(new Dictionary<string, string?> { [path] = secret.ToConfigurationValue() });
        return configuration.GetSection($"{SecurityConfiguration.SectionName}:{nameof(SecurityConfiguration.MagicLink)}")
            .GetOptionAware<MagicLinkSettings>()
            .Match(
                () => throw new InvalidOperationException("Magic link settings cannot be initialized."),
                value => value);
    }

    public static async Task<IResult> GetForwardedHeaders(ConfigurationFileCatalog catalog, CancellationToken cancellationToken) =>
        await catalog.Find(ConfigurationFileCatalog.BackendFile).Match(
            () => Task.FromResult<IResult>(Results.NotFound()),
            async target => Results.Json(await ForwardedHeadersSettings.ReadAsync(target, cancellationToken)));

    public static Task<IResult> UpdateForwardedHeaders(
        ForwardedHeadersSettings request,
        ConfigurationFileCatalog catalog,
        IOptions<SecurityConfiguration> security,
        ILogger<SettingsEndpoints> logger,
        CancellationToken cancellationToken) =>
        Modify(catalog.Find(ConfigurationFileCatalog.BackendFile), security, logger, async target =>
        {
            var configuration = new ForwardedHeadersConfiguration
            {
                Enabled = request.Enabled,
                KnownForwarders = request.KnownForwarders,
                ForwardLimit = request.ForwardLimit
            };
            if (request.KnownForwarders is null
                || ForwardedHeadersPolicy.TryCreate(configuration).Match(() => true, _ => false))
            {
                return Results.BadRequest();
            }

            await target.UpdateJsonAsync(root => ForwardedHeadersSettings.Write(root, configuration), cancellationToken);
            logger.LogInformation("Forwarded headers settings saved with {ForwarderCount} trusted entries", configuration.KnownForwarders.Length);
            return Results.NoContent();
        });

    public static Task<IResult> GetEmail(ConfigurationFileCatalog catalog) =>
        Task.FromResult(
            catalog.FindWithEditor(ConfigurationFileCatalog.EmailFile, ConfigurationFileCatalog.EmailEditor).Match(
                () => Results.NotFound(),
                file => Results.Json(file.ReadEmailConfiguration().ToSettings())));

    public static Task<IResult> UpdateEmail(
        EmailSettingsRequest request,
        ConfigurationFileCatalog catalog,
        IOptions<SecurityConfiguration> security,
        ILogger<SettingsEndpoints> logger,
        CancellationToken cancellationToken) =>
        Modify(
            catalog.FindWithEditor(ConfigurationFileCatalog.EmailFile, ConfigurationFileCatalog.EmailEditor),
            security,
            logger,
            async target =>
            {
                var configuration = target.ReadEmailConfiguration().Apply(request);

                return await configuration.Match(
                    () => Task.FromResult<IResult>(Results.BadRequest()),
                    async applied =>
                    {
                        await target.WriteEmailConfigurationAsync(applied, cancellationToken);

                        logger.LogInformation("Email provider of {File} set to {Provider}", () => [target.Name, applied.Provider]);

                        return Results.NoContent();
                    });
            });

    public static async Task<IResult> GetLogging(
        string file,
        ConfigurationFileCatalog catalog,
        CancellationToken cancellationToken) =>
        await catalog.FindWithEditor(file, ConfigurationFileCatalog.LoggingEditor).Match(
            () => Task.FromResult<IResult>(Results.NotFound()),
            async target => Results.Json((await target.ReadMinimumLevelAsync(cancellationToken)).ToSettings()));

    public static async Task<IResult> GetOpenTelemetry(
        string file,
        ConfigurationFileCatalog catalog,
        CancellationToken cancellationToken) =>
        await catalog.FindWithEditor(file, ConfigurationFileCatalog.LoggingEditor).Match(
            () => Task.FromResult<IResult>(Results.NotFound()),
            async target => Results.Json(await target.ReadOpenTelemetrySettingsAsync(cancellationToken)));

    private static async Task<IResult> GenerateSecret(
        FileInfo target,
        SettingsAction action,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var root = await target.ReadJsonAsync(cancellationToken);

        if (root.FindValue(action.Path).IsNone() && !action.CreatesMissing)
        {
            return Results.NotFound();
        }

        if (action == SettingsAction.VapidKeys)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var pair = key.ExportParameters(true);
            const string publicPath = "Backend:Notifications:WebPush:PublicKey";
            await target.SetJsonValuesAsync(new Dictionary<string, string?>
            {
                [KnownSettings.ActualPath(root, publicPath)] = WebEncoders.Base64UrlEncode([4, ..pair.Q.X!, ..pair.Q.Y!]),
                [KnownSettings.ActualPath(root, action.Path)] = WebEncoders.Base64UrlEncode(pair.D!)
            }, cancellationToken);
            logger.LogInformation("VAPID key pair of {File} generated", () => [target.Name]);
            return Results.Json(new SettingsActionResponse(action.Path, null));
        }

        var generated = action.Generate!();

        await target.SetJsonValuesAsync(
            new Dictionary<string, string?> { [action.Path] = generated.Value },
            cancellationToken);

        logger.LogInformation("Setting {Path} of {File} generated", () => [action.Path, target.Name]);

        return Results.Json(
            new SettingsActionResponse(action.Path, generated.OtpUri.Match<string?>(() => null, uri => uri)));
    }

    private static async Task<IResult> Modify(
        Option<FileInfo> target,
        IOptions<SecurityConfiguration> security,
        ILogger logger,
        Func<FileInfo, Task<IResult>> operation)
    {
        try
        {
            if (security.Value.ReadOnlyConfiguration)
            {
                return Results.Json(ConfigurationForbiddenResponse.ConfigurationReadOnly,
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return await target.Match(
                () => Task.FromResult<IResult>(Results.NotFound()),
                operation);
        }
        catch (ConfigurationSchemaException)
        {
            logger.LogWarning("Settings update rejected: configuration does not match its JSON schema");
            return Results.BadRequest();
        }
    }
}
