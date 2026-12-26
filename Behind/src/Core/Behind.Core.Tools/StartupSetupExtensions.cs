using System.Text;
using System.Text.Json.Nodes;
using Behind.Common.Modules;
using Behind.Common.Configuration;
using Behind.Common.Logging;
using Behind.Common.Security;
using Behind.Core.Common.Configuration;
using static Behind.Common.FunctionalExtensions;
using OpenTelemetry.Exporter;
using TotpValue = Behind.Core.Common.Configuration.Totp;

namespace Behind.Core.Tools;

public static class StartupSetupExtensions
{
    extension(StartupArtifact artifact)
    {
        public StartupArtifactAction PlanAction(bool force, bool skipExisting) =>
            artifact.OwnedPaths.Count(File.Exists) switch
            {
                0 => StartupArtifactAction.Generate,
                _ when force => StartupArtifactAction.Replace,
                var present when skipExisting && present == artifact.OwnedPaths.Count =>
                    StartupArtifactAction.Skip,
                _ => StartupArtifactAction.Conflict
            };
    }

    extension(StartupSetupRequest request)
    {
        public string DataPath(string name) =>
            Path.GetFullPath(Path.Combine(request.DataDirectory, name));

        public string ConfigPath(string name) =>
            Path.GetFullPath(Path.Combine(request.ConfigDirectory, name));

        public IReadOnlyList<StartupArtifact> Artifacts
        {
            get
            {
                var catalog = ModuleCatalog.Create(request.Modules.Modules).Match(
                    errors => throw new InvalidOperationException($"Invalid modules: {string.Join("; ", errors)}"),
                    value => value);
                var artifacts = new List<StartupArtifact>
                {
                    new(
                        request.ConfigPath(StartupSetupRequest.SecurityFileName),
                        [
                            request.ConfigPath(StartupSetupRequest.SecurityFileName),
                            request.DataPath(StartupSetupRequest.CertificateFileName)
                        ],
                        request.RenderSecurity),
                    request.ConfigurationArtifact(StartupSetupRequest.DatabaseFileName, request.RenderDatabase),
                    request.ConfigurationArtifact(StartupSetupRequest.BackendFileName, () => request.RenderBackend(catalog)),
                    request.ConfigurationArtifact(StartupSetupRequest.CachingFileName, RenderCaching),
                    request.ConfigurationArtifact(StartupSetupRequest.FrontendFileName, request.RenderFrontend),
                    request.ConfigurationArtifact(StartupSetupRequest.EmailFileName, RenderEmail),
                    request.ConfigurationArtifact(StartupSetupRequest.AppSettingsFileName, RenderAppSettings)
                };
                foreach (var module in catalog.Modules)
                {
                    foreach (var file in module.ConfigurationFiles)
                    {
                        if (artifacts.Any(artifact => string.Equals(
                                artifact.ConfigurationPath, request.ConfigPath(file), StringComparison.OrdinalIgnoreCase)))
                        {
                            throw new InvalidOperationException($"Module configuration file '{file}' conflicts with another startup artifact.");
                        }

                        var content = request.RenderModuleConfiguration(module, file);
                        artifacts.Add(request.ConfigurationArtifact(file, () => content));
                    }
                }

                return artifacts;
            }
        }

        public IReadOnlyList<StartupPlanStep> Plan =>
            [..request.Artifacts.Select(artifact =>
                new StartupPlanStep(artifact, artifact.PlanAction(request.Force, request.SkipExisting)))];

        public void Run(TextWriter output)
        {
            var plan = request.Plan;
            var directories = plan.SelectMany(step => step.Artifact.OwnedPaths)
                .Where(Directory.Exists).ToList();
            if (directories.Count > 0)
            {
                throw new IOException($"Expected files but found directories: {string.Join(", ", directories)}.");
            }

            var conflicts = plan.Where(step => step.Action == StartupArtifactAction.Conflict).ToList();

            if (conflicts.Count > 0)
            {
                throw new IOException(
                    $"Already exists: {string.Join(", ", conflicts.SelectMany(step => step.Artifact.OwnedPaths.Where(File.Exists)))}. "
                    + "Use --force to overwrite or --skip-existing to keep them.");
            }

            foreach (var step in plan)
            {
                var track = request.TrackGeneratedBackendConfiguration
                    && (step.Artifact.ConfigurationPath == request.ConfigPath(StartupSetupRequest.DatabaseFileName)
                        || step.Artifact.ConfigurationPath == request.ConfigPath(StartupSetupRequest.CachingFileName));
                step.Execute(output, track);
            }
        }

        private StartupArtifact ConfigurationArtifact(string fileName, Func<StartupRendering> render) =>
            new(request.ConfigPath(fileName), [request.ConfigPath(fileName)], render);

        private StartupRendering RenderSecurity()
        {
            var secretKey = TotpValue.Generate();
            var developerKey = TotpValue.Generate();
            var dataProtection = new DataProtectionSetupRequest(
                request.DataPath(StartupSetupRequest.CertificateFileName),
                request.DataPath(StartupSetupRequest.KeysDirectoryName),
                request.Password,
                None,
                request.Force).CreateCertificate();

            Directory.CreateDirectory(dataProtection.KeysPath);

            return new StartupRendering(
                new StartupSecurityFile(new StartupSecuritySection(
                    false,
                    request.EmailConfirmation,
                    false,
                    SecurityConfiguration.DefaultSignInNotificationTimeoutMilliseconds,
                    new SecurityAccountSettings(),
                    dataProtection,
                    secretKey,
                    new JwtSettings(request.Issuer, request.Audience, JwtSettings.GenerateSigningKey()),
                    new ElevationSettings(true, Some<SecretKey>(developerKey)),
                    new StartupMagicLinkSettings(
                        Uuid.CreateVersion7(DateTimeOffset.UtcNow),
                        MagicLinkSettings.DefaultRotationInterval,
                        MagicLinkSettings.DefaultRotationOverlap,
                        MagicLinkSettings.DefaultLinkLifetime,
                        MagicLinkSettings.DefaultRequestCooldown,
                        MagicLinkSettings.DefaultRequestLimit,
                        MagicLinkSettings.DefaultRequestWindow,
                        MagicLinkSettings.DefaultRedeemLimit,
                        MagicLinkSettings.DefaultRedeemWindow),
                    new OidcConfiguration()
                )).ToConfigurationJson(),
                [
                    $"Certificate: {dataProtection.CertificatePath}",
                    $"Authenticator URI of the secret key ({StartupSetupRequest.AdminAccount}): "
                    + secretKey.ToOtpUri(StartupSetupRequest.AdminAccount, TotpValue.Issuer),
                    $"Authenticator URI of the developer elevation key ({StartupSetupRequest.DeveloperAccount}): "
                    + developerKey.ToOtpUri(StartupSetupRequest.DeveloperAccount, TotpValue.Issuer)
                ]);
        }

        private StartupRendering RenderDatabase() =>
            new(
                new StartupDatabaseFile(
                    new Dictionary<string, string>
                    {
                        [StartupSetupRequest.ConnectionStringName] =
                            $"Data Source={request.DataPath(StartupSetupRequest.DatabaseFileNameInData)}"
                    },
                    new DatabaseConfiguration(
                        Some<Provider>(new Sqlite()),
                        Some(new DatabaseKey(StartupSetupRequest.ConnectionStringName)))
                ).ToConfigurationJson(),
                []);

        private StartupRendering RenderBackend(ModuleCatalog catalog) =>
            new(
                new StartupBackendFile(new StartupBackendSection(
                        Path.GetFullPath(request.DataDirectory),
                        new ContentRestrictionsConfiguration(),
                        new DownloadsConfiguration(),
                        new CommentsConfiguration(),
                        new AccountsConfiguration(),
                        new SchedulerConfiguration())
                    {
                        Modules = catalog.Modules
                            .Where(module => module.Key != ModuleAvailability.RequiredModule)
                            .ToDictionary(module => module.Key, _ => true)
                    })
                    .ToConfigurationJson(),
                []);

        private StartupRendering RenderFrontend() =>
            new(
                new StartupFrontendFile(new StartupFrontendSection(
                        request.FrontendUrl,
                        new StartupSiteSection(
                            StartupSetupRequest.DefaultTitle,
                            string.Empty,
                            StartupSetupRequest.DefaultLocale),
                        new SitesConfiguration { IndexSlug = string.Empty },
                        new GalleriesConfiguration(),
                        new CarouselsConfiguration(),
                        new StartupStaticFilesSection()))
                    .ToConfigurationJson(),
                []);

        private StartupRendering RenderModuleConfiguration(ModuleDescriptor module, string file)
        {
            var options = new JsonNodeOptions { PropertyNameCaseInsensitive = true };
            var root = new JsonObject(options);
            var fields = module.ConfigurationFields.Where(field =>
                string.Equals(field.File, file, StringComparison.OrdinalIgnoreCase)).ToArray();
            for (var index = 0; index < fields.Length; index++)
            {
                var path = fields[index].Path.Split(':');
                for (var otherIndex = index + 1; otherIndex < fields.Length; otherIndex++)
                {
                    var otherPath = fields[otherIndex].Path.Split(':');
                    var commonLength = Math.Min(path.Length, otherPath.Length);
                    if (path.Take(commonLength).SequenceEqual(otherPath.Take(commonLength), StringComparer.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            $"Conflicting configuration fields '{fields[index].Path}' and '{fields[otherIndex].Path}' in '{file}'.");
                    }
                }
            }

            foreach (var field in fields)
            {
                var value = field.StartupDefault.Match(
                    () => field.DefaultValue,
                    factory => factory(Path.GetFullPath(request.DataDirectory)));
                if (!field.Accepts(value))
                {
                    throw new InvalidOperationException($"Invalid startup default for '{field.Path}' in '{file}'.");
                }

                var segments = field.Path.Split(':');
                var parent = root;
                foreach (var segment in segments[..^1])
                {
                    if (!parent.ContainsKey(segment))
                    {
                        parent.Add(segment, new JsonObject(options));
                    }

                    parent = parent[segment] as JsonObject
                             ?? throw new InvalidOperationException($"Conflicting configuration field '{field.Path}' in '{file}'.");
                }

                if (parent.ContainsKey(segments[^1]))
                {
                    throw new InvalidOperationException($"Conflicting configuration field '{field.Path}' in '{file}'.");
                }

                parent.Add(segments[^1], JsonNode.Parse(value.GetRawText()));
            }

            var content = root.ToConfigurationJson();
            ConfigurationSchema.Validate(root);
            return new StartupRendering(content, []);
        }
    }

    private static StartupRendering RenderEmail() =>
        new(new StartupEmailFile(new LoggerEmailConfiguration()).ToConfigurationJson(), []);

    private static StartupRendering RenderCaching() =>
        new(new StartupCachingFile(
            new Dictionary<string, string> { ["CachingConnection"] = string.Empty },
            new CachingConfiguration { Key = Some(new CachingKey("CachingConnection")) })
            .ToConfigurationJson(), []);

    private const string AspNetCoreInstrumentation = nameof(OpenTelemetryConfiguration.Instrumentation.AspNetCoreInstrumentation);
    private const string HttpClientInstrumentation = nameof(OpenTelemetryConfiguration.Instrumentation.HttpClientInstrumentation);
    private const string RuntimeInstrumentation = nameof(OpenTelemetryConfiguration.Instrumentation.RuntimeInstrumentation);
    private const string OtlpExporter = nameof(OpenTelemetryConfiguration.Instrumentation.OtlpExporter);

    private static StartupRendering RenderAppSettings()
    {
        using var defaults = typeof(SerilogExtensions).Assembly
                                 .GetManifestResourceStream(SerilogExtensions.DefaultsResourceName)
                             ?? throw new InvalidOperationException(
                                 $"Embedded resource '{SerilogExtensions.DefaultsResourceName}' not found.");

        return new(
            new StartupAppSettingsFile(
                    JsonNode.Parse(defaults)?[StartupSetupRequest.SerilogSectionName]?.DeepClone(),
                    new StartupOpenTelemetrySection(
                        StartupSetupRequest.DefaultServiceName,
                        false,
                        new StartupOtlpExporterSection(
                            false,
                            StartupSetupRequest.DefaultOtlpEndpoint,
                            nameof(OtlpExportProtocol.Grpc),
                            [AspNetCoreInstrumentation, HttpClientInstrumentation, OtlpExporter]),
                        new StartupOtlpExporterSection(
                            false,
                            StartupSetupRequest.DefaultOtlpEndpoint,
                            nameof(OtlpExportProtocol.Grpc),
                            [AspNetCoreInstrumentation, HttpClientInstrumentation, RuntimeInstrumentation, OtlpExporter]),
                        new StartupOtlpLoggingSection(
                            false,
                            StartupSetupRequest.DefaultOtlpEndpoint,
                            nameof(OtlpExportProtocol.Grpc),
                            [OtlpExporter],
                            true,
                            true,
                            true)),
                    StartupSetupRequest.DefaultAllowedHosts)
                .ToConfigurationJson(),
            []);
    }

    extension(StartupPlanStep step)
    {
        public void Execute(TextWriter output, bool trackGeneratedConfiguration = false)
        {
            switch (step.Action)
            {
                case StartupArtifactAction.Skip:
                    output.WriteLine("Skipped (already exists): {0}", step.Artifact.ConfigurationPath);
                    break;
                case StartupArtifactAction.Replace:
                    step.Write(output, false);
                    break;
                default:
                    step.Write(output, trackGeneratedConfiguration && step.Action == StartupArtifactAction.Generate);
                    break;
            }
        }

        private void Write(TextWriter output, bool trackGeneratedConfiguration)
        {
            var rendering = step.Artifact.Render();

            ConfigurationSchema.Validate(JsonNode.Parse(rendering.Content));
            var content = Encoding.UTF8.GetBytes(rendering.Content);
            if (trackGeneratedConfiguration)
            {
                var snapshot = Path.Combine(
                    Path.GetDirectoryName(step.Artifact.ConfigurationPath)!,
                    $".helm-{Path.GetFileName(step.Artifact.ConfigurationPath)}");
                if (File.Exists(snapshot))
                {
                    if ((File.GetAttributes(snapshot) & FileAttributes.ReparsePoint) != 0
                        || !File.ReadAllBytes(snapshot).SequenceEqual(content))
                    {
                        throw new IOException($"Existing ownership snapshot does not match generated configuration: {snapshot}.");
                    }
                }
                else
                {
                    snapshot.WriteNewFile(content);
                }

                step.Artifact.ConfigurationPath.WriteNewFile(content);
            }
            else
            {
                step.Artifact.ConfigurationPath.WriteFileDirect(
                    content,
                    step.Action == StartupArtifactAction.Replace);
            }
            output.WriteLine("Created: {0}", step.Artifact.ConfigurationPath);
            rendering.Messages.ToList().ForEach(message => output.WriteLine(message));
        }
    }
}
