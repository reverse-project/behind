using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Converters;
using Behind.Common.Logging;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Filters;
using Behind.Common.WebApi.Handlers;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Common.WebApi.Infrastructure.StaticFiles;
using Behind.Common.WebApi.Middleware;
using Behind.Common.WebApi.Mcp;
using Behind.Common.WebApi.Security;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Converters;
using Behind.Core.Database.Queries;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Core.WebApi.Auditing;
using Behind.Core.WebApi.Authorization;
using Behind.Core.WebApi.ContentLinks;
using Behind.Core.WebApi.Captcha;
using Behind.Core.WebApi.TwoFactor;
using Behind.Core.WebApi.EmailSender;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Identity;
using Behind.Core.WebApi.MagicLinks;
using Behind.Core.WebApi.Middleware;
using Behind.Core.WebApi.Oidc;
using Behind.Core.WebApi.Scheduling;
using Behind.Core.WebApi.Settings;
using Behind.Core.WebApi.Layouts;
using Behind.Core.WebApi.Mcp;
using Behind.Core.WebApi.WebPush;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;
using Behind.Common.Database.Modules;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Behind.Core.WebApi;

[ExcludeFromCodeCoverage]
public static class WebApiExtensions
{
    extension(WebApplicationBuilder builder)
    {
        WebApplicationBuilder AddTypeDescriptors()
        {
            OptionTypeConverterRegistration.Register<SecretKey>();
            OptionTypeConverterRegistration.Register<Uuid>();
            OptionTypeConverterRegistration.Register<JwtSettings>();
            OptionTypeConverterRegistration.Register<MagicLinkSettings>();
            OptionTypeConverterRegistration.Register<DataProtectionSettings>();
            OptionTypeConverterRegistration.Register<ElevationSettings>();
            TypeDescriptor.AddAttributes(
                typeof(AuditLogEntry.AuditAction),
                new TypeConverterAttribute(typeof(AuditLogEntryAuditActionTypeConverter)));

            return builder;
        }

        WebApplicationBuilder AddDatabase(DatabaseConfiguration? databaseOverride)
        {
            builder.AddReloadableJsonFile("database.json", false);

            var database = databaseOverride ?? builder.Configuration
                    .GetSection(DatabaseConfiguration.SectionName)
                    .GetOptionAware<DatabaseConfiguration>().GetOrElse(new DatabaseConfiguration());
            database.RegisterSqlite(builder);
            database.RegisterPostgres(builder);

            return builder;
        }

        WebApplicationBuilder AddBackend()
        {
            builder.AddReloadableJsonFile("backend.json", false);
            builder.AddReloadableJsonFile("caching.json", true);
            builder.AddCaching();
            builder.Services.AddVfsContentStore(builder.Configuration);
            builder.Services.AddReloadableOptions(ForwardedHeadersPolicy.Read);
            builder.Services.PostConfigure<ForwardedHeadersOptions>(options =>
                options.ForwardedHeaders &= ~ForwardedHeaders.XForwardedFor);
            builder.Services.Configure<AccountsConfiguration>(
                builder.Configuration.GetSection(AccountsConfiguration.SectionName)
            );
            builder.Services.Configure<McpConfiguration>(
                builder.Configuration.GetSection(McpConfiguration.SectionName));
            builder.Services.Configure<CommentsConfiguration>(
                builder.Configuration.GetSection(CommentsConfiguration.SectionName)
            );
            builder.Services.Configure<ContentRestrictionsConfiguration>(
                builder.Configuration.GetSection(ContentRestrictionsConfiguration.SectionName)
            );
            builder.Services.Configure<SchedulerConfiguration>(
                builder.Configuration.GetSection(SchedulerConfiguration.SectionName));
            builder.Services.AddOptions<NotificationsConfiguration>()
                .Bind(builder.Configuration.GetSection(NotificationsConfiguration.SectionName))
                .Validate(settings => settings.IsValid,
                    "Notification limits must be positive and PageSize must not exceed MaxPageSize.")
                .ValidateOnStart();
            builder.Services.Configure<DownloadsConfiguration>(
                builder.Configuration.GetSection(DownloadsConfiguration.SectionName)
            );

            return builder;
        }

        WebApplicationBuilder AddEmail()
        {
            builder.AddReloadableJsonFile("email.json", false);
            builder.Services.AddReloadableOptions<EmailConfiguration>(
                EmailConfiguration.SectionName,
                () => new LoggerEmailConfiguration());

            builder.Services.AddTransient<IEmailSender>(EmailSenderExtensions.CurrentInstance);
            builder.Services.AddTransient<IEmailSender<ApplicationUser>>(EmailSenderExtensions.CurrentInstance);
            builder.Services.AddTransient<IMagicLinkEmailSender>(EmailSenderExtensions.CurrentInstance);
            builder.Services.AddTransient<IModuleEmailSender, ModuleEmailSender>();

            return builder;
        }

        WebApplicationBuilder AddSecurity()
        {
            builder.AddReloadableJsonFile("security.json", true);

            SecurityConfiguration securityConfiguration = builder.Configuration
                .GetSection(SecurityConfiguration.SectionName)
                .GetOptionAware<SecurityConfiguration>().GetOrElse(new SecurityConfiguration());

            builder.Services.AddReloadableOptions(SecurityConfiguration.SectionName, () => new SecurityConfiguration());

            builder.Services.AddElevationRateLimiting();
            builder.Services.AddConfirmationEmailRateLimiting();
            builder.Services.AddCaptcha();
            builder.Services.AddTwoFactor();

            builder.Services.AddSingleton(services => ConfigurationFileCatalog.For(
                builder.Environment.ContentRootPath,
                services.GetRequiredService<ModuleCatalog>().ConfigurationFiles,
                services.GetRequiredService<ModuleCatalog>().Modules.Select(module => module.Key)) with
                {
                    ModuleConfigurationFields = [..services.GetRequiredService<ModuleCatalog>().Modules
                        .SelectMany(module => module.ConfigurationFields)]
                });
            builder.Services.AddMagicLink(
                new FileInfo(Path.Combine(builder.Environment.ContentRootPath, "security.json"))
            );

            builder.AddReloadableJsonFile("frontend.json", true);
            builder.Services.Configure<FrontendConfiguration>(
                builder.Configuration.GetSection(FrontendConfiguration.SectionName)
            );
            builder.Services.Configure<SitesConfiguration>(
                builder.Configuration.GetSection(SitesConfiguration.SectionName)
            );

            builder.Services.Configure<GalleriesConfiguration>(
                builder.Configuration.GetSection(GalleriesConfiguration.SectionName)
            );

            builder.Services.Configure<CarouselsConfiguration>(
                builder.Configuration.GetSection(CarouselsConfiguration.SectionName)
            );

            securityConfiguration.DataProtection.Match(
                none: () => builder,
                settings =>
                {
                    builder.Services.AddCertificateProtectedDataProtection(
                        builder.Environment.ApplicationName,
                        settings.KeysPath,
                        settings.CertificatePath,
                        settings.CertificatePassword
                    );
                    return builder;
                });

            builder.Services.AddScoped<IPasswordHasher<ApplicationUser>, DomainPasswordHasher<ApplicationUser>>();
            builder.Services.AddScoped<IUserStore<ApplicationUser>, IdentityStore>();
            builder.Services.AddScoped<IRoleStore<ApplicationRole>, IdentityStore>();

            builder.Services.AddIdentityCore<ApplicationUser>(options =>
                {
                    options.User.RequireUniqueEmail = true;
                    options.Password.RequireNonAlphanumeric = false;
                    options.Password.RequireDigit = false;
                    options.Password.RequireLowercase = false;
                    options.Password.RequireUppercase = false;
                })
                .AddRoles<ApplicationRole>()
                .AddSignInManager()
                .AddDefaultTokenProviders();
            builder.Services.AddScoped<RoleManager<ApplicationRole>, CaseSensitiveRoleManager>();

            builder.Services.AddGrantAuthorization();

            builder.Services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                })
                .AddJwtBearer();
            builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<SecurityConfiguration>>((options, security) =>
                {
                    options.TokenValidationParameters = security.Value.Jwt.Match(
                        none: () => JwtSettingsExtensions.RejectingValidationParameters,
                        jwtSettings => jwtSettings.ValidationParameters);
                });
            builder.Services.AddOptionsCacheInvalidation<SecurityConfiguration, JwtBearerOptions>();

            builder.AddOidc();

            return builder;
        }

        WebApplicationBuilder AddServices()
        {
            builder.Services.AddSingleton<ILayoutService, LayoutService>();
            builder.Services.AddScoped<IDatabaseMigrationOperation, DatabaseMigratorOperation>();
            builder.Services.AddScoped<Behind.Common.Database.Modules.IModuleCreationOrder, ModuleCreationOrder>();
            builder.Services.AddScoped<IAuditLogEntryQueries, AuditLogEntryQueries>();
            builder.Services.AddScoped<IUserQueries, UserQueries>();
            builder.Services.AddScoped<IEmailQueries, EmailQueries>();
            builder.Services.AddScoped<IPasswordQueries, PasswordQueries>();
            builder.Services.AddScoped<IRoleQueries, RoleQueries>();
            builder.Services.AddScoped<IEmailCommands, EmailCommands>();
            builder.Services.AddScoped<IPasswordCommands, PasswordCommands>();
            builder.Services.AddScoped<IUserCommands, UserCommands>();
            builder.Services.AddScoped<UserProfiles>();
            builder.Services.AddScoped<Behind.Common.Database.Modules.IModuleUsers>(
                provider => provider.GetRequiredService<UserProfiles>());
            builder.Services.AddScoped<Behind.Common.Database.Modules.IModulePrincipals, ModulePrincipals>();
            builder.Services.AddScoped<IModuleIdentity, ModuleIdentity>();
            builder.Services.AddScoped<IModuleSiteVersions, ModuleSiteVersions>();
            builder.Services.AddScoped<IContentLocalePermission, NewsCommentLocalePermission>();
            builder.Services.AddScoped<IContentLocalePermission, ChatMessageLocalePermission>();
            builder.Services.AddScoped<IContentLocalePermission, VfsFileLocalePermission>();
            builder.Services.AddScoped<IUserSettingQueries, UserSettingQueries>();
            builder.Services.AddScoped<IUserSettingCommands, UserSettingCommands>();
            builder.Services.AddScoped<IRoleCommands, RoleCommands>();
            builder.Services.AddScoped<IAccessQueries, AccessQueries>();
            builder.Services.AddScoped<IAccessCommands, AccessCommands>();
            builder.Services.AddScoped<SessionQueries>();
            builder.Services.AddScoped<ISessionQueries, McpSessionQueries>();
            builder.Services.AddScoped<IServiceUserStore, ServiceUserStore>();
            builder.Services.AddScoped<IMcpServer, McpServer>();
            builder.Services.AddScoped<IModuleMcpToolCatalog, ModuleMcpToolCatalog>();
            builder.Services.AddScoped<IMcpRequestDispatcher, McpRequestDispatcher>();
            builder.Services.AddScoped<ISessionCommands, SessionCommands>();
            builder.Services.AddScoped<IUserManagementQueries, UserManagementQueries>();
            builder.Services.AddScoped<IWallOfShameQueries, WallOfShameQueries>();
            builder.Services.AddScoped<IWallOfShameCommands, WallOfShameCommands>();
            builder.Services.AddScoped<ISiteQueries, SiteQueries>();
            builder.Services.AddScoped<ISiteCommands, SiteCommands>();
            builder.Services.AddScoped<INewsQueries, NewsQueries>();
            builder.Services.AddScoped<INewsCommands, NewsCommands>();
            builder.Services.AddScoped<INewsCategoryQueries, NewsCategoryQueries>();
            builder.Services.AddScoped<INewsCategoryCommands, NewsCategoryCommands>();
            builder.Services.AddScoped<INewsCommentQueries, NewsCommentQueries>();
            builder.Services.AddScoped<INewsCommentCommands, NewsCommentCommands>();
            builder.Services.AddScoped<INewsThankQueries, NewsThankQueries>();
            builder.Services.AddScoped<ContentLinkProviderCatalog>();
            builder.Services.AddScoped<IContentLinks, ContentLinkService>();
            builder.Services.AddScoped<CoreContentLinkProvider>();
            builder.Services.AddScoped<IChatStore, ChatStore>();
            builder.Services.AddPrivateMessagingServices();
            builder.Services.AddScoped<PrivateMessageEmailStore>();
            builder.Services.AddScoped<PrivateMessageEmailDispatcher>();
            builder.Services.AddHostedService<PrivateMessageEmailService>();
            builder.Services.AddScoped<IReportEvidenceSource, PrivateMessageReportEvidenceSource>();
            builder.Services.AddScoped<ReportStore>();
            builder.Services.AddScoped<NotificationStore>();
            builder.Services.AddScoped<IModuleNotifications>(services => services.GetRequiredService<NotificationStore>());
            builder.Services.AddScoped<NotificationInbox>();
            builder.Services.AddScoped<IModuleNotificationAccess, CoreNotificationAccess>();
            builder.Services.AddNotificationPush();
            builder.Services.AddScoped<CoreReportEvidenceQueries>();
            builder.Services.AddScoped<ReportEmailDispatcher>();
            builder.Services.AddScoped<IArticleQueries, ArticleQueries>();
            builder.Services.AddScoped<IArticleCommands, ArticleCommands>();
            builder.Services.AddScoped<IArticleCategoryQueries, ArticleCategoryQueries>();
            builder.Services.AddScoped<IArticleCategoryCommands, ArticleCategoryCommands>();
            builder.Services.AddScoped<IGalleryQueries, GalleryQueries>();
            builder.Services.AddScoped<IGalleryCommands, GalleryCommands>();
            builder.Services.AddScoped<ICarouselQueries, CarouselQueries>();
            builder.Services.AddScoped<ICarouselCommands, CarouselCommands>();
            builder.Services.AddScoped<GalleryThumbnails>();
            builder.Services.AddScoped<IDownloadQueries, DownloadQueries>();
            builder.Services.AddScoped<IDownloadFolderCommands, DownloadFolderCommands>();
            builder.Services.AddScoped<IDownloadCommands, DownloadCommands>();
            builder.Services.AddScoped<IMenuQueries, MenuQueries>();
            builder.Services.AddScoped<IMenuCommands, MenuCommands>();
            builder.Services.AddScoped<IMenuItemQueries, MenuItemQueries>();
            builder.Services.AddScoped<IMenuItemCommands, MenuItemCommands>();
            builder.Services.AddScoped<IRouteAliasQueries, RouteAliasQueries>();
            builder.Services.AddScoped<IRouteAliasCommands, RouteAliasCommands>();
            builder.Services.AddScoped<IMessageQueries, MessageQueries>();
            builder.Services.AddScoped<IMessageCommands, MessageCommands>();
            builder.Services.AddScoped<IScheduleQueries, ScheduleQueries>();
            builder.Services.AddScoped<IScheduleCommands, ScheduleCommands>();
            builder.Services.AddScoped<IScheduleRunQueries, ScheduleRunQueries>();
            builder.Services.AddScoped<IScheduleRunCommands, ScheduleRunCommands>();
            builder.Services.AddScoped<IScheduleParticipantQueries, ScheduleParticipantQueries>();
            builder.Services.AddScoped<IScheduledAction, SessionCleanupScheduledAction>();
            builder.Services.AddScoped<IScheduledAction, VfsCleanupScheduledAction>();
            builder.Services.AddScoped<IScheduledAction, DatabaseMigratorScheduledAction>();
            builder.Services.AddSingleton<IScheduleRunner, ScheduleRunner>();
            builder.Services.AddHostedService<ScheduleService>();
            builder.Services.AddScoped<IAccessSettingsQueries, AccessSettingsQueries>();
            builder.Services.AddScoped<IAccessSettingsCommands, AccessSettingsCommands>();
            builder.Services.AddScoped<IUserApprovalQueries, UserApprovalQueries>();
            builder.Services.AddScoped<IUserApprovalCommands, UserApprovalCommands>();
            builder.Services.AddScoped<AccessGate>();
            builder.Services.AddScoped<IRawDatabaseQueries, RawDatabaseQueries>();
            builder.Services.AddScoped<IRawDatabaseCommands, RawDatabaseCommands>();
            builder.Services.AddScoped<UserManagementGate>();
            builder.Services.AddScoped<IMagicLinkCommands, MagicLinkCommands>();
            builder.Services.AddScoped<IMagicLinkQueries, MagicLinkQueries>();
            builder.Services.AddScoped<IPasswordResetGrants, PasswordResetGrants>();
            builder.Services.AddScoped<ITwoFactorQueries, TwoFactorQueries>();
            builder.Services.AddScoped<ITwoFactorCommands, TwoFactorCommands>();
            builder.Services.AddScoped<IAuditActorProvider, HttpAuditActorProvider>();
            builder.Services.TryAddSingleton(TimeProvider.System);
            builder.Services.AddAccessCatalog();

            return builder;
        }

        WebApplicationBuilder AddFrontend()
        {
            builder.Services.AddStaticFrontend();
            builder.Services.AddReloadableOptions(
                FrontendOptions.Read);
            builder.Services.AddSingleton(
                new LocaleCatalog(EmbeddedFrontend.CreateFileProvider(builder.Environment.WebRootPath)));

            return builder;
        }

        public WebApplicationBuilder AddCore(DatabaseConfiguration? databaseOverride = null)
        {
            builder.Services.AddModule(CoreModule.Descriptor);
            builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
            builder.Services.AddExceptionHandler<SqliteConcurrencyExceptionHandler>();
            builder.Services.AddExceptionHandler<UnhandledExceptionHandler>();
            builder.Services.AddHttpContextAccessor();

            return builder
                .AddTypeDescriptors()
                .AddOpenApi()
                .AddDatabase(databaseOverride)
                .AddBackend()
                .AddEmail()
                .AddServices()
                .AddSecurity()
                .AddDatabaseMigrator()
                .AddFrontend();
        }
    }

    extension(WebApplication application)
    {
        public WebApplication UseCore()
        {
            application.UseMiddleware<DynamicForwardedHeadersMiddleware>();
            application.UseCorrelationId();
            application.UseRequestLogging();
            application.UseExceptionHandler(_ => { });
            application.UseMiddleware<McpMiddleware>();
            application.UseRouting();
            application.UseMiddleware<ModuleAvailabilityMiddleware>();
            application.UseStaticFrontend(EmbeddedFrontend.CreateFileProvider(
                application.Environment.WebRootPath,
                application.Services.GetRequiredService<ModuleCatalog>()));
            application.UseETag();
            application.MapOpenApi();
            application.MapMcp();

            application.MapGet("/config", ConfigEndpoint.ExecuteGet)
                .RequireAuthorization(GrantName.Of(GrantArea.Configuration, GrantAction.Read));

            var configurationManage = GrantName.Of(GrantArea.Configuration, GrantAction.Manage);

            application.MapGet("/settings", SettingsEndpoints.Get)
                .RequireAuthorization(GrantName.Of(GrantArea.Configuration, GrantAction.Read))
                .Produces<SettingsResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapGet("/settings/forwarded-headers", SettingsEndpoints.GetForwardedHeaders)
                .RequireAuthorization(GrantName.Of(GrantArea.Configuration, GrantAction.Read))
                .Produces<ForwardedHeadersConfiguration>().Produces(401).Produces(403).Produces(404);

            application.MapPut("/settings/forwarded-headers", SettingsEndpoints.UpdateForwardedHeaders)
                .RequireAuthorization(configurationManage)
                .AddEndpointFilter<SettingsAuditFilter>()
                .Produces(204).Produces(400).Produces(401).Produces<ConfigurationForbiddenResponse>(403).Produces(404).Produces(500);

            application.MapGet("/settings/email", SettingsEndpoints.GetEmail)
                .RequireAuthorization(GrantName.Of(GrantArea.Configuration, GrantAction.Read))
                .Produces<EmailSettingsResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapGet(OidcSettingsEndpoints.Route, OidcSettingsEndpoints.Get)
                .RequireAuthorization(GrantName.Of(GrantArea.Configuration, GrantAction.Read))
                .WithSummary("Read OpenID Connect provider settings without exposing client secrets")
                .Produces<OidcSettings>()
                .Produces(401).Produces(403).Produces(404).Produces(500);

            application.MapPut(OidcSettingsEndpoints.Route, OidcSettingsEndpoints.Update)
                .RequireAuthorization(configurationManage)
                .AddEndpointFilter<SettingsAuditFilter>()
                .WithSummary("Save OpenID Connect provider configuration")
                .Produces(204).Produces(400).Produces(401)
                .Produces<ConfigurationForbiddenResponse>(403)
                .Produces(404).Produces(500);

            application.MapPut("/settings/email", SettingsEndpoints.UpdateEmail)
                .RequireAuthorization(configurationManage)
                .AddEndpointFilter<DataAnnotationValidationFilter<EmailSettingsRequest>>()
                .AddEndpointFilter<SettingsAuditFilter>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces<ConfigurationForbiddenResponse>(403)
                .Produces(404)
                .Produces(500);

            application.MapGet("/settings/{file}/logging", SettingsEndpoints.GetLogging)
                .RequireAuthorization(GrantName.Of(GrantArea.Configuration, GrantAction.Read))
                .Produces<LoggingSettingsResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapGet("/settings/{file}/opentelemetry", SettingsEndpoints.GetOpenTelemetry)
                .RequireAuthorization(GrantName.Of(GrantArea.Configuration, GrantAction.Read))
                .Produces<OpenTelemetrySettingsResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPut("/settings/{file}", SettingsEndpoints.Update)
                .RequireAuthorization(configurationManage)
                .AddEndpointFilter<DataAnnotationValidationFilter<SettingsUpdateRequest>>()
                .AddEndpointFilter<SettingsAuditFilter>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces<ConfigurationForbiddenResponse>(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/settings/{file}/generate", SettingsEndpoints.Generate)
                .RequireAuthorization(configurationManage)
                .AddEndpointFilter<DataAnnotationValidationFilter<SettingsActionRequest>>()
                .AddEndpointFilter<SettingsAuditFilter>()
                .Produces<SettingsActionResponse>()
                .Produces(400)
                .Produces(401)
                .Produces<ConfigurationForbiddenResponse>(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/settings/{file}/rotate", SettingsEndpoints.Rotate)
                .RequireAuthorization(configurationManage)
                .AddEndpointFilter<DataAnnotationValidationFilter<SettingsActionRequest>>()
                .AddEndpointFilter<SettingsAuditFilter>()
                .Produces<SettingsActionResponse>()
                .Produces(400)
                .Produces(401)
                .Produces<ConfigurationForbiddenResponse>(403)
                .Produces(404)
                .Produces(500);

            application.MapGet("/auditLog", AuditLogEntryEndpoints.Get)
                .RequireAuthorization(GrantName.Of(GrantArea.AuditLog, GrantAction.Read))
                .Produces<PageResponse<AuditLogItem>>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapGet("/auditLog/entityTypes", AuditLogEntryEndpoints.GetEntityTypes)
                .RequireAuthorization(GrantName.Of(GrantArea.AuditLog, GrantAction.Read))
                .WithSummary("List recorded audit entity types")
                .WithDescription("Returns the distinct entity types recorded in the audit log.")
                .Produces<IReadOnlyList<string>>()
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.UseDownloadUploadLimit();
            application.UseRateLimiter();
            application.UseAuthentication();
            application.UseMiddleware<AuthenticationTransactionMiddleware>();
            application.UseSessionValidation();
            application.UseAuthorization();
            application.UseAccessGate();
            application.UseMiddleware<ContentRestrictionMiddleware>();
            application.UseMiddleware<ContentLocaleMiddleware>();
            application.UseDeletedRecordsVisibility();

            application.MapGet("/session", SessionEndpoints.Get)
                .Produces<SessionResponse>()
                .Produces(401)
                .Produces(409)
                .Produces(500);

            application.MapGet("/sign/in/oidc/providers", OidcSignInEndpoints.Providers)
                .WithSummary("List enabled OpenID Connect sign-in providers")
                .Produces<OidcSignInEndpoints.ProviderResponse[]>();
            application.MapGet("/sign/in/oidc/{id}", OidcSignInEndpoints.Challenge)
                .WithSummary("Start an OpenID Connect authorization code flow with PKCE")
                .Produces(302).Produces(400).Produces(404);
            application.MapPost("/sign/in/oidc/redeem", OidcSignInEndpoints.Redeem)
                .WithSummary("Redeem a single-use, browser-bound OpenID Connect sign-in ticket")
                .AddEndpointFilter<DataAnnotationValidationFilter<OidcSignInEndpoints.RedeemRequest>>()
                .RequireAuthenticationTransaction()
                .Produces<SignInEndpoints.SignInResponse>()
                .Produces<TwoFactorChallengeResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404).Produces(500);

            application.MapGet("/sessions", SessionListEndpoints.Get)
                .Produces<SessionListResponse>()
                .Produces(401)
                .Produces(500);

            application.MapGet("/about", AboutEndpoints.Get)
                .Produces<AboutResponse>();

            application.MapGet(ModuleEndpoints.Route, ModuleEndpoints.Get)
                .Produces<ModulesResponse>();

            application.MapGet("/generator/qrcode/{data}", QrCodeGeneratorEndpoints.Get)
                .RequireAuthorization()
                .Produces<string>(200, QrCodeGeneratorEndpoints.SvgContentType)
                .Produces(400)
                .Produces(401);

            application.MapGet("/wallOfShame", WallOfShameEndpoints.Get)
                .Produces<PageResponse<WallOfShameItem>>()
                .Produces(500);

            var userManagement = GrantName.Of(GrantArea.User, GrantAction.Manage);

            application.MapGet("/users", UserManagementEndpoints.Get)
                .RequireAuthorization(userManagement)
                .Produces<UserListResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapPost("/users/{id:guid}/elevate/{role}", UserManagementEndpoints.Elevate)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/users/{id:guid}/deelevate/{role}", UserManagementEndpoints.Deelevate)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/users/{id:guid}/pin/unset", UserManagementEndpoints.UnsetPin)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404);

            application.MapPost("/users/{id:guid}/sign/out", UserManagementEndpoints.SignOut)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/users/{id:guid}/ban", UserManagementEndpoints.Ban)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .AddEndpointFilter<DataAnnotationValidationFilter<UserManagementEndpoints.BanRequest>>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/users/{id:guid}/unban", UserManagementEndpoints.Unban)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/users/{id:guid}/confirm/email", UserManagementEndpoints.ConfirmEmail)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/users/{id:guid}/delete", UserManagementEndpoints.Delete)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(GrantName.Of(GrantArea.User, GrantAction.Delete))
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/users/{id:guid}/restore", UserManagementEndpoints.Restore)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/users/{id:guid}/hard/delete", UserManagementEndpoints.HardDelete)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(409)
                .Produces(500);

            application.MapPost("/users/{id:guid}/impersonate", ImpersonationEndpoints.Start)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(GrantName.Of(GrantArea.Impersonation, GrantAction.Manage))
                .Produces<SignInEndpoints.SignInResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/impersonation/stop", ImpersonationEndpoints.Stop)
                .Produces(204)
                .Produces(401)
                .Produces(409)
                .Produces(500);

            application.MapGet("/users/{id:guid}/access", UserAccessEndpoints.Get)
                .RequireAuthorization(userManagement)
                .Produces<UserAccessResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPut("/users/{id:guid}/access", UserAccessEndpoints.Set)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(userManagement)
                .AddEndpointFilter<DataAnnotationValidationFilter<UserAccessEndpoints.UserAccessRequest>>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            var roleManagement = GrantName.Of(GrantArea.Role, GrantAction.Manage);

            application.MapGet("/roles", RoleManagementEndpoints.Get)
                .RequireAuthorization(roleManagement)
                .Produces<RoleListResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapPost("/roles", RoleManagementEndpoints.Create)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(roleManagement)
                .AddEndpointFilter<DataAnnotationValidationFilter<RoleManagementEndpoints.CreateRoleRequest>>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(409)
                .Produces(500);

            application.MapPut("/roles/{id:guid}/access", RoleManagementEndpoints.SetAccess)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(roleManagement)
                .AddEndpointFilter<DataAnnotationValidationFilter<RoleManagementEndpoints.AccessRequest>>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/roles/{id:guid}/reset-grants", RoleManagementEndpoints.ResetGrants)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(roleManagement)
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPut("/roles/{id:guid}/developer", RoleManagementEndpoints.SetDeveloper)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(roleManagement)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(409)
                .Produces(500);

            application.MapPost("/roles/{id:guid}/restore", RoleManagementEndpoints.Restore)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(RoleManagementEndpoints.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/roles/{id:guid}/hard/delete", RoleManagementEndpoints.HardDelete)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(RoleManagementEndpoints.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(409)
                .Produces(500);

            application.MapPost("/roles/{id:guid}/delete", RoleManagementEndpoints.Delete)
                .WithMetadata(new AccountManagementMetadata())
                .RequireAuthorization(GrantName.Of(GrantArea.Role, GrantAction.Delete))
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            var siteRead = GrantName.Of(GrantArea.Site, GrantAction.Read);
            var siteWrite = GrantName.Of(GrantArea.Site, GrantAction.Write);

            application.MapGet("/sites/index", SiteEndpoints.GetIndex)
                .Produces<PublicSiteResponse>()
                .Produces(404)
                .Produces(500);

            application.MapGet("/sites/index-route", SiteEndpoints.GetIndexRoute)
                .Produces<string>(200, "text/plain")
                .Produces(500);

            application.MapGet("/sites/slug/{slug}", SiteEndpoints.GetPublic)
                .Produces<PublicSiteResponse>()
                .Produces(404)
                .Produces(500);

            application.MapGet("/sites/images/{id:guid}", SiteImageEndpoints.Get)
                .Produces(200)
                .Produces(404)
                .Produces(500);

            application.MapPost("/sites/images", SiteImageEndpoints.Upload)
                .RequireAuthorization(siteWrite)
                .DisableAntiforgery()
                .Produces<SiteImageResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces<SiteImageLimitResponse>(413)
                .Produces(415)
                .Produces(500);

            application.MapGet("/sites/settings", SiteEndpoints.GetSettings)
                .RequireAuthorization(siteRead)
                .Produces<SiteSettingsResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapGet("/sites", SiteEndpoints.List)
                .RequireAuthorization(siteRead)
                .Produces<SiteListResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapPost("/sites", SiteEndpoints.Create)
                .RequireAuthorization(siteWrite)
                .AddEndpointFilter<DataAnnotationValidationFilter<SaveSiteRequest>>()
                .Produces<SiteSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces<SiteConflictResponse>(409)
                .Produces(500);

            application.MapGet("/sites/{id:guid}", SiteEndpoints.GetHistory)
                .RequireAuthorization(siteRead)
                .Produces<SiteHistoryResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapGet("/sites/{id:guid}/versions/{version:long}", SiteEndpoints.GetVersion)
                .RequireAuthorization(siteRead)
                .Produces<SiteVersionResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/sites/{id:guid}/versions", SiteEndpoints.SaveVersion)
                .RequireAuthorization(siteWrite)
                .AddEndpointFilter<DataAnnotationValidationFilter<SaveSiteRequest>>()
                .Produces<SiteSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces<SiteConflictResponse>(409)
                .Produces(500);

            application.MapPost("/sites/{id:guid}/delete", SiteEndpoints.Delete)
                .RequireAuthorization(GrantName.Of(GrantArea.Site, GrantAction.Delete))
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/sites/{id:guid}/restore", SiteEndpoints.Restore)
                .RequireAuthorization(SiteEndpoints.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces<SiteConflictResponse>(409)
                .Produces(500);

            application.MapPost("/sites/{id:guid}/hard/delete", SiteEndpoints.HardDelete)
                .RequireAuthorization(SiteEndpoints.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/sites/{id:guid}/versions/{version:long}/activate", SiteEndpoints.Activate)
                .RequireAuthorization(siteWrite)
                .Produces<SiteSavedResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces<SiteConflictResponse>(409)
                .Produces(500);

            var newsRead = GrantName.Of(GrantArea.News, GrantAction.Read);
            var newsWrite = GrantName.Of(GrantArea.News, GrantAction.Write);
            var newsDelete = GrantName.Of(GrantArea.News, GrantAction.Delete);

            application.MapGet("/content-links/targets", ContentLinkEndpoints.SearchTargets)
                .WithSummary("Search public content-link targets from installed modules.")
                .Produces<IReadOnlyList<ContentLinkTargetInfo>>()
                .Produces(400)
                .Produces(500);

            application.MapGet("/news", NewsEndpoints.List)
                .Produces<PublicNewsListResponse>()
                .Produces(400)
                .Produces(500);

            application.MapGet("/news/categories", NewsCategoryEndpoints.ListActive)
                .Produces<IReadOnlyList<NewsCategoryItem>>()
                .Produces(500);

            application.MapGet("/news/manage", NewsEndpoints.Manage)
                .RequireAuthorization(newsRead)
                .Produces<NewsManageResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapGet("/news/categories/manage", NewsCategoryEndpoints.Manage)
                .RequireAuthorization(newsRead)
                .Produces<NewsCategoryManageResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapGet("/news/{id:guid}/versions", NewsEndpoints.GetHistory)
                .RequireAuthorization(newsRead)
                .Produces<NewsHistoryResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapGet("/news/{id:guid}/versions/{version:long}", NewsEndpoints.GetVersion)
                .RequireAuthorization(newsRead)
                .Produces<NewsDetailResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapGet($"{VfsTypes.NewsImageUrl}/{{id:guid}}", SiteImageEndpoints.GetNews)
                .Produces(200)
                .Produces(404)
                .Produces(500);

            application.MapPost("/news/images", SiteImageEndpoints.UploadNews)
                .RequireAuthorization(newsWrite)
                .DisableAntiforgery()
                .Produces<SiteImageResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces<SiteImageLimitResponse>(413)
                .Produces(415)
                .Produces(500);

            application.MapGet("/news/{id:guid}", NewsEndpoints.Get)
                .Produces<NewsDetailResponse>()
                .Produces(404)
                .Produces(500);

            application.MapGet("/news/{id:guid}/thanks", NewsThanksEndpoints.List)
                .WithSummary("List public thankers for the published translation announced by a live News item.")
                .Produces<NewsThanksResponse>()
                .Produces(404).Produces(500);

            application.MapPost("/news/{id:guid}/thanks", NewsThanksEndpoints.Thank)
                .WithSummary("Thank an exact published FanSub translation announced by a live News item.")
                .RequireAuthorization()
                .Produces(204).Produces(401).Produces(404).Produces(500);

            application.MapPost("/news", NewsEndpoints.Create)
                .RequireAuthorization(newsWrite)
                .AddEndpointFilter<DataAnnotationValidationFilter<NewsEndpoints.SaveNewsRequest>>()
                .Produces<NewsSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces<NewsConflictResponse>(409)
                .Produces(500);

            application.MapPost("/news/{id:guid}/versions", NewsEndpoints.SaveVersion)
                .RequireAuthorization(newsWrite)
                .AddEndpointFilter<DataAnnotationValidationFilter<NewsEndpoints.SaveNewsRequest>>()
                .Produces<NewsSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces<NewsConflictResponse>(409)
                .Produces(500);

            application.MapPost("/news/{id:guid}/links", NewsEndpoints.SaveLinks)
                .RequireAuthorization(newsWrite)
                .WithSummary("Set the exact published translation release announced by a News item.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404).Produces(409);

            application.MapPost("/news/{id:guid}/versions/{version:long}/activate", NewsEndpoints.Activate)
                .RequireAuthorization(newsWrite)
                .Produces<NewsSavedResponse>()
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces<NewsConflictResponse>(409)
                .Produces(500);

            application.MapPost("/news/{id:guid}/delete", NewsEndpoints.Delete)
                .RequireAuthorization(newsDelete)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/news/{id:guid}/restore", NewsEndpoints.Restore)
                .RequireAuthorization(NewsEndpoints.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/news/{id:guid}/hard/delete", NewsEndpoints.HardDelete)
                .RequireAuthorization(NewsEndpoints.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(409)
                .Produces(500);

            application.MapPost("/news/categories", NewsCategoryEndpoints.Create)
                .RequireAuthorization(newsWrite)
                .AddEndpointFilter<DataAnnotationValidationFilter<NewsCategoryEndpoints.SaveNewsCategoryRequest>>()
                .Produces<NewsSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces<NewsConflictResponse>(409)
                .Produces(500);

            application.MapPost("/news/categories/{id:guid}", NewsCategoryEndpoints.Update)
                .RequireAuthorization(newsWrite)
                .AddEndpointFilter<DataAnnotationValidationFilter<NewsCategoryEndpoints.SaveNewsCategoryRequest>>()
                .Produces<NewsSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces<NewsConflictResponse>(409)
                .Produces(500);

            application.MapPost("/news/categories/{id:guid}/links", NewsCategoryEndpoints.SaveLinks)
                .RequireAuthorization(newsWrite)
                .WithSummary("Set the public module links for a News category.")
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(409)
                .Produces(500);

            application.MapPost("/news/categories/{id:guid}/delete", NewsCategoryEndpoints.Delete)
                .RequireAuthorization(newsDelete)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/news/categories/{id:guid}/restore", NewsCategoryEndpoints.Restore)
                .RequireAuthorization(NewsEndpoints.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces<NewsConflictResponse>(409)
                .Produces(500);

            application.MapPost("/news/categories/{id:guid}/hard/delete", NewsCategoryEndpoints.HardDelete)
                .RequireAuthorization(NewsEndpoints.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(409)
                .Produces(500);

            application.MapGet("/comments/settings", CommentsEndpoints.GetSettings)
                .Produces<CommentsSettingsResponse>()
                .Produces(500);

            application.MapGet("/news/{id:guid}/comments", NewsCommentEndpoints.List)
                .RequireCommentsOf(CommentsConfiguration.NewsEntity)
                .Produces<PageResponse<NewsCommentItem>>()
                .Produces(404)
                .Produces(500);

            application.MapPost("/news/{id:guid}/comments", NewsCommentEndpoints.Add)
                .RequireCommentsOf(CommentsConfiguration.NewsEntity)
                .RequireAuthorization()
                .AddEndpointFilter<DataAnnotationValidationFilter<NewsCommentEndpoints.SaveNewsCommentRequest>>()
                .Produces<NewsSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(404)
                .Produces(500);

            application.MapPost("/news/comments/{commentId:guid}", NewsCommentEndpoints.Update)
                .RequireCommentsOf(CommentsConfiguration.NewsEntity)
                .RequireAuthorization()
                .AddEndpointFilter<DataAnnotationValidationFilter<NewsCommentEndpoints.SaveNewsCommentRequest>>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost("/news/comments/{commentId:guid}/delete", NewsCommentEndpoints.Delete)
                .RequireCommentsOf(CommentsConfiguration.NewsEntity)
                .RequireAuthorization()
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapArticleEndpoints();
            application.MapGalleryEndpoints();
            application.MapCarouselEndpoints();
            application.MapTwoFactorEndpoints();
            application.MapDownloadEndpoints();
            application.MapMenuEndpoints();
            application.MapLayoutEndpoints();
            application.MapWidgetEndpoints();
            application.MapRouteAliasEndpoints();
            application.MapMessageEndpoints();
            application.MapScheduleEndpoints();
            application.MapPrivateMessageEndpoints();
            application.MapNotificationEndpoints();
            application.MapNotificationPushEndpoints();
            application.MapReportEndpoints();
            application.MapAccessEndpoints();
            application.MapRawDatabaseEndpoints();
            application.MapContentRestrictionEndpoints();
            application.MapContentAgeOptionEndpoints();
            application.MapContentLocaleEndpoints();
            application.UseDatabaseMigrator();

            application.MapGet("/users/profiles/{id:guid}", PublicProfileEndpoints.Get)
                .WithSummary("Read a public profile and the current actor's moderation permissions.")
                .Produces<PublicProfileEndpoints.ProfileResponse>().Produces(404);
            application.MapGet("/users/profiles/{id:guid}/sections", PublicProfileEndpoints.GetSections)
                .WithSummary("Read public profile sections from enabled modules.")
                .Produces<PublicProfileEndpoints.ProfileSectionsResponse>().Produces(404);
            application.MapGet("/profile/details", PublicProfileEndpoints.GetDetails)
                .WithSummary("Read your private birthday and public email visibility preference.")
                .Produces<PublicProfileEndpoints.DetailsResponse>().Produces(401);
            application.MapGet("/profile/emails", ProfileEmailEndpoints.Get)
                .WithSummary("List your email addresses and their confirmation status.")
                .Produces<ProfileEmailEndpoints.AddressesResponse>().Produces(401).Produces(403);
            application.MapPost("/profile/emails", ProfileEmailEndpoints.Save)
                .WithMetadata(new AccountManagementMetadata())
                .AddEndpointFilter<DataAnnotationValidationFilter<ProfileEmailEndpoints.AddressRequest>>()
                .RequireRateLimiting(ConfirmationEmailExtensions.ResendRateLimitPolicy)
                .WithSummary("Add an email address and request confirmation when required.")
                .Produces<ProfileEmailEndpoints.SavedAddress>(201).Produces(400).Produces(401).Produces(403).Produces(409).Produces(429);
            application.MapPut("/profile/emails/{id:guid}", ProfileEmailEndpoints.Save)
                .WithMetadata(new AccountManagementMetadata())
                .AddEndpointFilter<DataAnnotationValidationFilter<ProfileEmailEndpoints.AddressRequest>>()
                .RequireRateLimiting(ConfirmationEmailExtensions.ResendRateLimitPolicy)
                .WithSummary("Change an email address, resetting its confirmation when required.")
                .Produces<ProfileEmailEndpoints.SavedAddress>().Produces(400).Produces(401).Produces(403).Produces(404).Produces(409).Produces(429);
            application.MapDelete("/profile/emails/{id:guid}", ProfileEmailEndpoints.Remove)
                .WithMetadata(new AccountManagementMetadata())
                .WithSummary("Remove an email address, retaining at least one address.")
                .Produces(204).Produces(401).Produces(403).Produces(404).Produces(409);
            application.MapPost("/profile/emails/{id:guid}/confirmation", ProfileEmailEndpoints.Resend)
                .RequireRateLimiting(ConfirmationEmailExtensions.ResendRateLimitPolicy)
                .WithSummary("Resend confirmation for one of your unconfirmed email addresses.")
                .Produces(204).Produces(401).Produces(403).Produces(404).Produces(429).Produces(503);
            application.MapPut("/profile/details", PublicProfileEndpoints.SetDetails)
                .RequireAuthenticationTransaction()
                .WithSummary("Replace your optional private birthday and public email visibility preference.")
                .Produces(204).Produces(400).Produces(401);

            application.MapGet("/profile/picture", ProfilePictureEndpoints.Get)
                .WithSummary("Read your current profile picture reference.");
            application.MapPost("/profile/picture", ProfilePictureEndpoints.Upload)
                .WithSummary("Upload and attach a profile picture (PNG, JPEG, GIF or WebP; up to 2 MiB).")
                .Produces<ImageUploadResponse>().Produces(400).Produces(401).Produces(413).Produces(415)
                .DisableAntiforgery();
            application.MapDelete("/profile/picture", ProfilePictureEndpoints.Remove)
                .WithSummary("Remove your profile picture.").Produces(204).Produces(401);
            application.MapGet("/profile/images/{id:guid}", ProfilePictureEndpoints.Image)
                .WithSummary("Serve a currently referenced profile image.").Produces(200).Produces(404);

            var subaccounts = application.MapGroup("/profile/subaccounts")
                .WithMetadata(new SubaccountTransactionMetadata())
                .RequireAuthorization()
                .AddEndpointFilter(new SubaccountFeatureFilter(false));
            var links = subaccounts.MapGroup("")
                .AddEndpointFilter(new SubaccountFeatureFilter(true));
            links.MapGet("/candidates", SubaccountLinkEndpoints.Candidates);
            links.MapGet("/requests", SubaccountLinkEndpoints.Requests);
            links.MapPost("/{userId:guid}/request", SubaccountLinkEndpoints.RequestLink)
                .RequireAuthenticationTransaction();
            links.MapPost("/requests/{requestId:guid}/confirm", SubaccountLinkEndpoints.Confirm)
                .RequireAuthenticationTransaction();
            links.MapPost("/requests/{requestId:guid}/decline", SubaccountLinkEndpoints.Decline)
                .RequireAuthenticationTransaction();
            links.MapDelete("/{userId:guid}", SubaccountLinkEndpoints.Release)
                .RequireAuthenticationTransaction();

            subaccounts.MapPost("/{userId:guid}/pin-proof", PinMagicProof.Request)
                .RequireAccountMode(AccountMode.MagicLink)
                .RequireRateLimiting(MagicLinkExtensions.RequestRateLimitPolicy);
            subaccounts.MapGet("", SubaccountEndpoints.List);
            subaccounts.MapPost("", SubaccountEndpoints.Create)
                .AddEndpointFilter<DataAnnotationValidationFilter<SubaccountEndpoints.CreateRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(TwoFactorExtensions.RateLimitPolicy);
            subaccounts.MapPut("/{userId:guid}", SubaccountEndpoints.Update)
                .AddEndpointFilter<DataAnnotationValidationFilter<SubaccountEndpoints.UpdateRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(TwoFactorExtensions.RateLimitPolicy);
            subaccounts.MapPut("/{userId:guid}/pin", SubaccountEndpoints.ChangePin)
                .AddEndpointFilter<DataAnnotationValidationFilter<SubaccountEndpoints.PinRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(TwoFactorExtensions.RateLimitPolicy);
            subaccounts.MapPost("/{userId:guid}/switch", SubaccountEndpoints.Switch)
                .RequireAccountMode(AccountMode.SubaccountSwitch)
                .AddEndpointFilter<DataAnnotationValidationFilter<SubaccountEndpoints.SwitchRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(TwoFactorExtensions.RateLimitPolicy);

            application.MapPut("/profile/displayName", ProfileEndpoints.ChangeDisplayName)
                .AddEndpointFilter<DataAnnotationValidationFilter<ProfileEndpoints.DisplayNameRequest>>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(500);

            application.MapPut("/profile/password", ProfileEndpoints.ChangePassword)
                .WithMetadata(new AccountManagementMetadata())
                .AddEndpointFilter<DataAnnotationValidationFilter<ProfileEndpoints.NewPasswordRequest>>()
                .RequireAuthenticationTransaction()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapGet("/profile/settings", UserSettingEndpoints.Get)
                .Produces<IReadOnlyDictionary<string, string>>()
                .Produces(401)
                .Produces(500);

            application.MapPut("/profile/settings/{key}", UserSettingEndpoints.Set)
                .AddEndpointFilter<DataAnnotationValidationFilter<UserSettingEndpoints.UserSettingRequest>>()
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(404)
                .Produces(500);

            application.MapGet("/locales", LocaleEndpoints.Get)
                .Produces<IReadOnlyList<LocaleInfo>>();

            application.MapPost("/session/elevate/administrator", ElevationEndpoints.ElevateAdministrator)
                .AddEndpointFilter<DataAnnotationValidationFilter<ElevationEndpoints.ElevationRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(ElevationExtensions.RateLimitPolicy)
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(429)
                .Produces(500);

            application.MapPost("/session/elevate/developer", ElevationEndpoints.ElevateDeveloper)
                .AddEndpointFilter<DataAnnotationValidationFilter<ElevationEndpoints.ElevationRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(ElevationExtensions.RateLimitPolicy)
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(429)
                .Produces(500);

            application.MapGet("/accounts/settings", AccountsEndpoints.GetSettings)
                .Produces<AccountsSettingsResponse>()
                .Produces(500);

            application.MapGet(CaptchaExtensions.ChallengeRoute, CaptchaEndpoints.GetChallenge)
                .RequireRateLimiting(CaptchaExtensions.RateLimitPolicy)
                .Produces<CaptchaChallenge>()
                .Produces(429)
                .Produces(500);

            application.MapPost("/sign/up/password", SignUpEndpoints.SignUpPassword)
                .AddEndpointFilter<DataAnnotationValidationFilter<SignUpEndpoints.PasswordRequest>>()
                .RequireCaptcha<SignUpEndpoints.PasswordRequest>()
                .Produces(204)
                .Produces(400)
                .Produces(409)
                .Produces(500);

            application.MapPost(SignUpEndpoints.ConfirmEmailRoute, SignUpEndpoints.ConfirmEmail)
                .AddEndpointFilter<DataAnnotationValidationFilter<SignUpEndpoints.ConfirmEmailRequest>>()
                .Produces(204)
                .Produces(400)
                .Produces(500);

            application.MapPost(SignUpEndpoints.ResendConfirmationRoute, SignUpEndpoints.ResendConfirmation)
                .AddEndpointFilter<DataAnnotationValidationFilter<SignUpEndpoints.ResendConfirmationRequest>>()
                .RequireCaptcha<SignUpEndpoints.ResendConfirmationRequest>()
                .RequireRateLimiting(ConfirmationEmailExtensions.ResendRateLimitPolicy)
                .Produces(204)
                .Produces(400)
                .Produces(404)
                .Produces(429)
                .Produces(500);

            application.MapPost("/sign/in/password", SignInEndpoints.SignInPassword)
                .RequireAccountMode(AccountMode.Password)
                .AddEndpointFilter<DataAnnotationValidationFilter<SignInEndpoints.PasswordRequest>>()
                .RequireCaptcha<SignInEndpoints.PasswordRequest>()
                .RequireAuthenticationTransaction()
                .Produces(200)
                .Produces(400)
                .Produces(401)
                .Produces(500);

            application.MapPost("/sign/in/passkey/options", PrimaryPasskeyEndpoints.Options)
                .RequireAccountMode(AccountMode.PrimaryPasskey)
                .AddEndpointFilter<DataAnnotationValidationFilter<PrimaryPasskeyEndpoints.OptionsRequest>>()
                .RequireCaptcha<PrimaryPasskeyEndpoints.OptionsRequest>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(TwoFactorExtensions.RateLimitPolicy)
                .Produces<PasskeyAssertionChallenge>()
                .Produces(400)
                .Produces(404)
                .Produces(429)
                .Produces(500);

            application.MapPost("/sign/in/passkey/legacy-link", PrimaryPasskeyEndpoints.RequestLegacyLink)
                .RequireAccountMode(AccountMode.PrimaryPasskey)
                .AddEndpointFilter<DataAnnotationValidationFilter<PrimaryPasskeyEndpoints.OptionsRequest>>()
                .RequireCaptcha<PrimaryPasskeyEndpoints.OptionsRequest>()
                .RequireRateLimiting(MagicLinkExtensions.RequestRateLimitPolicy)
                .Produces(204);

            application.MapPost("/sign/in/passkey/legacy-options", PrimaryPasskeyEndpoints.LegacyOptions)
                .RequireAccountMode(AccountMode.PrimaryPasskey)
                .AddEndpointFilter<DataAnnotationValidationFilter<PrimaryPasskeyEndpoints.LegacyLinkRequest>>()
                .RequireRateLimiting(TwoFactorExtensions.RateLimitPolicy)
                .Produces<PasskeyAssertionChallenge>()
                .Produces(401);

            application.MapPost("/sign/in/passkey", PrimaryPasskeyEndpoints.Verify)
                .RequireAccountMode(AccountMode.PrimaryPasskey)
                .AddEndpointFilter<DataAnnotationValidationFilter<PrimaryPasskeyEndpoints.AssertionRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(TwoFactorExtensions.RateLimitPolicy)
                .Produces(200)
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(429)
                .Produces(500);

            application.MapPost("/sign/in/magiclink", SignInEndpoints.RequestMagicLink)
                .RequireAccountMode(AccountMode.MagicLink)
                .AddEndpointFilter<DataAnnotationValidationFilter<SignInEndpoints.MagicLinkRequest>>()
                .RequireCaptcha<SignInEndpoints.MagicLinkRequest>()
                .RequireAuthenticationTransaction(StatusCodes.Status204NoContent)
                .RequireRateLimiting(MagicLinkExtensions.RequestRateLimitPolicy)
                .Produces(204)
                .Produces(400)
                .Produces(404)
                .Produces(429)
                .Produces(500);

            application.MapPost("/sign/in/magiclink/redeem", SignInEndpoints.SignInMagicLink)
                .AddEndpointFilter<DataAnnotationValidationFilter<SignInEndpoints.MagicLinkSignInRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(MagicLinkExtensions.RedeemRateLimitPolicy)
                .Produces(200)
                .Produces(400)
                .Produces(401)
                .Produces(404)
                .Produces(429)
                .Produces(500);

            application.MapPost(PasswordResetEndpoints.Route, PasswordResetEndpoints.Reset)
                .AddEndpointFilter<DataAnnotationValidationFilter<PasswordResetEndpoints.PasswordResetRequest>>()
                .RequireAuthenticationTransaction()
                .RequireRateLimiting(MagicLinkExtensions.RedeemRateLimitPolicy)
                .Produces(204)
                .Produces(400)
                .Produces(401)
                .Produces(404)
                .Produces(429)
                .Produces(500);

            application.MapPost("/sign/out", SignOutEndpoints.SignOut)
                .Produces(204)
                .Produces(401)
                .Produces(500);

            application.MapPost("/sign/out/all", SignOutEndpoints.SignOutAll)
                .WithMetadata(new AccountManagementMetadata())
                .Produces(204)
                .Produces(401)
                .Produces(500);

            application.Logger.LogInformation(
                "Core web api configured for environment {EnvironmentName} with content root {ContentRootPath}",
                () => [application.Environment.EnvironmentName, application.Environment.ContentRootPath]);

            return application;
        }
    }
}