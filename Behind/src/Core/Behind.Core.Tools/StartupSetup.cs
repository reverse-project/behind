using System.Text.Json.Nodes;
using Behind.Common.Configuration;
using Behind.Core.Common.Configuration;

namespace Behind.Core.Tools;

public sealed record StartupSetupRequest(
    string DataDirectory,
    string ConfigDirectory,
    string Issuer,
    string Audience,
    bool EmailConfirmation,
    string Password,
    bool Force,
    bool SkipExisting,
    string FrontendUrl = StartupSetupRequest.DefaultFrontendUrl
)
{
    public const string AppSettingsFileName = "appsettings.json";
    public const string SecurityFileName = "security.json";
    public const string DatabaseFileName = "database.json";
    public const string BackendFileName = "backend.json";
    public const string CachingFileName = "caching.json";
    public const string FrontendFileName = "frontend.json";
    public const string EmailFileName = "email.json";
    public const string ForumFileName = "forum.json";
    public const string OperatorFileName = "operator.json";
    public const string MarkdownViewerFileName = "markdownviewer.json";
    public const string CertificateFileName = "dataprotection.pfx";
    public const string KeysDirectoryName = "DataProtection-Keys";
    public const string DatabaseFileNameInData = "web.db";
    public const string DocsDirectoryName = "docs";
    public const string DocsSiteDirectoryName = "docs-site";
    public const string ConnectionStringName = "DefaultConnection";
    public const string DefaultIssuer = "Behind Backend";
    public const string DefaultAudience = "Behind Frontend";
    public const string DefaultTitle = "Behind";
    public const string DefaultLocale = "en-US";
    public const string DefaultFrontendUrl = "http://localhost:8080/";
    public const string DefaultServiceName = "Behind";
    public const string DefaultOtlpEndpoint = "http://localhost:4317";
    public const string DefaultAllowedHosts = "*";
    public const string SerilogSectionName = "Serilog";
    public const string AdminAccount = "admin";
    public const string DeveloperAccount = "developer";
}

public enum StartupArtifactAction
{
    Generate,
    Skip,
    Replace,
    Conflict
}

public sealed record StartupArtifact(
    string ConfigurationPath,
    IReadOnlyList<string> OwnedPaths,
    Func<StartupRendering> Render
);

public sealed record StartupRendering(string Content, IReadOnlyList<string> Messages);

public sealed record StartupPlanStep(StartupArtifact Artifact, StartupArtifactAction Action);

public sealed record StartupSecurityFile(StartupSecuritySection Security);

public sealed record StartupSecuritySection(
    bool ReadOnlyConfiguration,
    bool EmailConfirmation,
    bool TwoFactorRequired,
    int SignInNotificationTimeoutMilliseconds,
    SecurityAccountSettings Accounts,
    DataProtectionSettings DataProtection,
    SecretKey SecretKey,
    JwtSettings Jwt,
    ElevationSettings Elevation,
    StartupMagicLinkSettings MagicLink,
    OidcConfiguration Oidc
);

public sealed record StartupMagicLinkSettings(
    SecretKey ActualSecret,
    TimeSpan RotationInterval,
    TimeSpan RotationOverlap,
    TimeSpan LinkLifetime,
    TimeSpan RequestCooldown,
    int RequestLimit,
    TimeSpan RequestWindow,
    int RedeemLimit,
    TimeSpan RedeemWindow
);

public sealed record StartupDatabaseFile(
    IReadOnlyDictionary<string, string> ConnectionStrings,
    DatabaseConfiguration Database
);

public sealed record StartupBackendFile(StartupBackendSection Backend);

public sealed record StartupCachingFile(
    IReadOnlyDictionary<string, string> ConnectionStrings,
    CachingConfiguration Caching);

public sealed record StartupBackendSection(
    string DataDirectory,
    ContentRestrictionsConfiguration ContentRestrictions,
    DownloadsConfiguration Downloads,
    CommentsConfiguration Comments,
    AccountsConfiguration Accounts,
    SchedulerConfiguration Scheduler
)
{
    public IReadOnlyDictionary<string, bool> Modules { get; init; } = new Dictionary<string, bool>
    {
        ["contact"] = true,
        ["quotes"] = true,
        ["sport"] = true,
        ["forum"] = true,
        ["operator"] = true,
        ["markdownviewer"] = true
    };

    public ForwardedHeadersConfiguration ForwardedHeaders { get; init; } = new();

    public McpConfiguration Mcp { get; init; } = new();

    public NotificationsConfiguration Notifications { get; init; } = new();

    public int AuditSearchMaxEntries { get; init; } = new BackendConfiguration().AuditSearchMaxEntries;

    public int AuditSearchMaxCandidates { get; init; } = new BackendConfiguration().AuditSearchMaxCandidates;
}

public sealed record StartupFrontendFile(StartupFrontendSection Frontend);

public sealed record StartupFrontendSection(
    string Url,
    StartupSiteSection Site,
    SitesConfiguration Sites,
    GalleriesConfiguration Galleries,
    CarouselsConfiguration Carousels,
    StartupStaticFilesSection StaticFiles
);

public sealed record StartupSiteSection(string Title, string Copyright, string DefaultLocale);

public sealed record StartupStaticFilesSection
{
    public IReadOnlyList<string> CompressedMimeTypes { get; init; } =
    [
        "text/html",
        "text/css",
        "text/javascript",
        "application/javascript",
        "application/manifest+json",
        "image/svg+xml",
        "text/plain"
    ];

    public bool Minify { get; init; } = true;

    public bool Compress { get; init; } = true;

    public string DefaultFile { get; init; } = "index.html";

    public string CacheControl { get; init; } = "no-cache";

    public string ContentSecurityPolicy { get; init; } =
        "default-src 'self'; script-src 'self' 'unsafe-eval'; style-src 'self'; img-src 'self' data:; " +
        "connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    public string ReferrerPolicy { get; init; } = "no-referrer";
}

public sealed record StartupEmailFile(EmailConfiguration Email);

public sealed record StartupAppSettingsFile(
    JsonNode? Serilog,
    StartupOpenTelemetrySection OpenTelemetry,
    string AllowedHosts
);

public sealed record StartupOpenTelemetrySection(
    string ServiceName,
    bool IsEnabled,
    StartupOtlpExporterSection Traces,
    StartupOtlpExporterSection Metrics,
    StartupOtlpLoggingSection Logging
);

public sealed record StartupOtlpExporterSection(
    bool IsEnabled,
    string Endpoint,
    string Protocol,
    IReadOnlyList<string> Instruments
);

public sealed record StartupOtlpLoggingSection(
    bool IsEnabled,
    string Endpoint,
    string Protocol,
    IReadOnlyList<string> Instruments,
    bool IncludeFormattedMessage,
    bool IncludeScopes,
    bool ParseStateValues
);

// Module configuration files: modules never become dependencies of Core, so their defaults are mirrored
// here and StartupSetupTests binds them back to the module records.
public sealed record StartupForumFile(StartupForumSection Forum);

public sealed record StartupOperatorFile(
    StartupOperatorExecutionSection OperatorExecution,
    StartupOperatorScheduleSection OperatorSchedule,
    StartupOperatorUploadSection OperatorUpload,
    StartupOperatorSection Operator);

public sealed record StartupOperatorUploadSection
{
    public int MaximumFileBytes { get; init; } = 10_485_760;
    public int MaximumBatchBytes { get; init; } = 52_428_800;
    public int MaximumFilesPerBatch { get; init; } = 100;
    public int MaximumRequestOverheadBytes { get; init; } = 1_048_576;
    public int MaximumBoundaryCharacters { get; init; } = 128;
    public IReadOnlyList<object> Sites { get; init; } = [];
}

public sealed record StartupOperatorExecutionSection
{
    public StartupOperatorSnowflakeSection Snowflake { get; init; } = new();
    public int DefaultRandomTextLength { get; init; } = 16;
    public string DefaultRandomAlphabet { get; init; } = "alphanumeric";
    public string DefaultRandomCharacters { get; init; } = "";
    public int MaximumRandomTextLength { get; init; } = 1024;
    public int MaximumAlphabetCharacters { get; init; } = 256;
    public int DefaultGeneratorCount { get; init; } = 1;
    public int MaximumGeneratorItems { get; init; } = 1000;
    public int MaximumTextCharacters { get; init; } = 1_000_000;
    public int MaximumListItems { get; init; } = 10_000;
    public int MaximumFileEntriesPerPage { get; init; } = 100;
    public int MaximumStructuredDataDepth { get; init; } = 64;
    public long MaximumJsonSchemaEvaluations { get; init; } = 1_000_000;
    public long MaximumXmlSchemaEvaluations { get; init; } = 1_000_000;
    public int XzCompressionPreset { get; init; }
    public int MaximumRegexItems { get; init; } = 10_000;
    public int MaximumRegexPatternCharacters { get; init; } = 2048;
    public int RegexTimeoutMilliseconds { get; init; } = 100;
    public int MaximumTemplateOutputCharacters { get; init; } = 1_000_000;
    public int MaximumTemplateValues { get; init; } = 1_000;
    public int MaximumTemplateExpansions { get; init; } = 1000;
    public string DefaultMergeSeparator { get; init; } = "";
    public string DefaultMergeMode { get; init; } = "list";
    public string DefaultTemplateEscape { get; init; } = "none";
    public string DefaultStringReplacement { get; init; } = "";
    public int MaximumStringRepeatCount { get; init; } = 1000;
    public long DefaultCounterStart { get; init; } = 1;
    public long DefaultCounterStep { get; init; } = 1;
    public int DefaultCounterPad { get; init; }
    public int MaximumCounterPaddingCharacters { get; init; } = 32;
    public string DefaultTimestampFormat { get; init; } = "o";
    public string TimestampUnixFormat { get; init; } = "unix";
    public int MaximumTimestampFormatCharacters { get; init; } = 64;
    public string DefaultHashAlgorithm { get; init; } = "SHA256";
    public string DefaultHashEncoding { get; init; } = "hex";
    public string DefaultDateTimeFormat { get; init; } = "O";
    public int MaximumDateTimeFormatCharacters { get; init; } = 256;
    public int MaximumCalculationExpressionCharacters { get; init; } = 4096;
    public int MaximumCalculationOperations { get; init; } = 4096;
    public int MaximumCalculationNesting { get; init; } = 64;
    public int MaximumCalculationNodes { get; init; } = 500;
    public int MaximumCalculationVariables { get; init; } = 256;
}

public sealed record StartupOperatorSnowflakeSection
{
    public int TimeoutSeconds { get; init; } = 300;
    public long MaximumResultBytes { get; init; } = 16_777_216;
    public int MaximumRows { get; init; } = 1_000;
    public int MaximumColumns { get; init; } = 64;
    public int MaximumParameters { get; init; } = 256;
    public int MaximumParameterCharacters { get; init; } = 1_000_000;
    public int MaximumQueryCharacters { get; init; } = 1_000_000;
}

public sealed record StartupOperatorScheduleSection
{
    public string ServiceUserId { get; init; } = "";
    public int GraphOptionPageSize { get; init; } = 100;
}

public sealed record StartupOperatorSection
{
    public StartupOperatorHttpSection Http { get; init; } = new();
}

public sealed record StartupOperatorHttpSection
{
    public int TimeoutMilliseconds { get; init; } = 30000;
    public int MaximumResponseBytes { get; init; } = 1048576;
    public int MaximumRequestBytes { get; init; } = 1048576;
    public int MaximumResponseHeadersKilobytes { get; init; } = 32;
    public int MaximumRequestHeaders { get; init; } = 32;
    public int MaximumRequestHeaderBytes { get; init; } = 16384;
    public int MaximumRequestHeaderValueBytes { get; init; } = 4096;
    public int MaximumAuthorizationBytes { get; init; } = 4096;
}

public sealed record StartupForumSection
{
    public string Moderation { get; init; } = "Post";

    public bool AllowBoardOverrides { get; init; }

    public bool AllowUserOverrides { get; init; }
}

public sealed record StartupMarkdownViewerFile(StartupMarkdownViewerSection MarkdownViewer);

public sealed record StartupMarkdownViewerSection(
    string SourceDirectory,
    string OutputDirectory,
    string Title,
    string DefaultDocument
)
{
    public const string DefaultTitle = "Documentation";
    public const string DefaultDocumentName = "README.md";
}
