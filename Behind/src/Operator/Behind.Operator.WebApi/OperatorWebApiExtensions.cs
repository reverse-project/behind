using Behind.Common.Configuration;
using Behind.Common.Modules;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Domain;
using Behind.Operator.Http;
using Behind.Operator.Snowflake;
using Behind.Operator.WebApi.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Behind.Operator.WebApi;

public static class OperatorWebApiExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddOperator()
        {
            builder.AddReloadableJsonFile("operator.json", true);
            builder.Services.AddOptions<OperatorBuiltInNodeConfiguration>()
                .Bind(builder.Configuration.GetSection("OperatorExecution"))
                .Validate(settings =>
                {
                    settings.Validate();
                    return true;
                }, "Invalid Operator execution settings.")
                .ValidateOnStart();
            builder.Services.AddOptions<OperatorScheduleConfiguration>()
                .Bind(builder.Configuration.GetSection("OperatorSchedule"))
                .Validate(settings => settings.GraphOptionPageSize > 0
                    && (string.IsNullOrWhiteSpace(settings.ServiceUserId)
                        || Guid.TryParse(settings.ServiceUserId, out var id) && id != Guid.Empty),
                    "Invalid Operator schedule settings.")
                .ValidateOnStart();
            builder.Services.AddOptions<OperatorUploadConfiguration>()
                .Bind(builder.Configuration.GetSection("OperatorUpload"))
                .Validate(settings => settings.IsValid(), "Invalid Operator upload settings.")
                .ValidateOnStart();
            builder.Services.AddOptions<OperatorReportRetentionConfiguration>()
                .Bind(builder.Configuration.GetSection("OperatorReportRetention"))
                .Validate(settings => settings.RetentionDays is >= 0 and <= 36500
                    && settings.MaxGroupsPerSweep is >= 1 and <= 10000,
                    "Invalid Operator report retention settings.")
                .ValidateOnStart();
            builder.Services.TryAddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<OperatorInProcessExecutionDrain>();
            builder.Services.AddHostedService<OperatorExecutionDrainService>();
            builder.Services.AddScoped<OperatorReportRetention>();
            builder.Services.AddHostedService<OperatorReportRetentionService>();
            builder.Services.AddModule(OperatorModule.Descriptor).AddOperatorDatabase();
            builder.Services.AddSingleton<OperatorPayloadProtection>();
            builder.Services.AddSingleton<IOperatorDataStorage, OperatorDataProtection>();
            builder.Services.AddScoped<IOperatorDataManagement, OperatorDataManagement>();
            builder.Services.AddScoped<IOperatorReportManagement, OperatorReportManagement>();
            builder.Services.AddScoped<OperatorConnectionManagement>();
            builder.Services.AddScoped<OperatorSecretAccess>();
            builder.Services.AddScoped<IOperatorSecretStore, OperatorSecretStore>();
            builder.Services.AddSingleton<OperatorRunSnapshotProtection>();
            builder.Services.AddSingleton<IOperatorRunStorage>(services =>
                services.GetRequiredService<OperatorRunSnapshotProtection>());
            builder.Services.AddScoped<IScheduledAction, OperatorGraphScheduledAction>();
            builder.Services.Configure<OperatorHttpConfiguration>(builder.Configuration.GetSection("Operator:Http"));
            builder.Services.AddOperatorHttpExecutor();
            builder.Services.Configure<SnowflakeOperatorConfiguration>(
                builder.Configuration.GetSection("OperatorExecution:Snowflake"));
            builder.Services.AddScoped<IOperatorNodeExecutor, OperatorSnowflakeExecutor>();
            builder.Services.AddScoped<OperatorBuiltInExecutorSet>();
            foreach (var graphFiles in new[] { true, false })
            {
                builder.Services.AddScoped<IOperatorNodeExecutor>(services => new OperatorFileDeleteExecutor(
                    graphFiles, services.GetRequiredService<IOperatorContext>(),
                    services.GetRequiredService<IModuleFiles>()));
                foreach (var writeText in new[] { false, true })
                {
                    builder.Services.AddScoped<IOperatorNodeExecutor>(services => new OperatorFileWriteExecutor(
                        graphFiles, writeText, services.GetRequiredService<IOperatorContext>(),
                        services.GetRequiredService<IModuleFiles>(),
                        services.GetRequiredService<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>().Value));
                }
                foreach (var stage in new[] { OperatorStage.DataCollection, OperatorStage.Execution })
                {
                    builder.Services.AddScoped<IOperatorNodeExecutor>(services => new OperatorFileListExecutor(
                        graphFiles, stage, services.GetRequiredService<IOperatorContext>(),
                        services.GetRequiredService<IModuleFiles>(),
                        services.GetRequiredService<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>().Value));
                    foreach (var readText in new[] { false, true })
                    {
                        builder.Services.AddScoped<IOperatorNodeExecutor>(services => new OperatorFileReadExecutor(
                            graphFiles, stage, services.GetRequiredService<IOperatorContext>(),
                            services.GetRequiredService<IModuleFiles>(),
                            services.GetRequiredService<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>().Value, readText));
                    }
                    foreach (var existsOnly in new[] { false, true })
                    {
                        builder.Services.AddScoped<IOperatorNodeExecutor>(services => new OperatorFileMetadataExecutor(
                            graphFiles, existsOnly, stage, services.GetRequiredService<IOperatorContext>(),
                            services.GetRequiredService<IModuleFiles>(),
                            services.GetRequiredService<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>().Value));
                    }
                }
            }
            foreach (var executor in OperatorBuiltInNodeExecutors.CreateAll())
            {
                var reference = executor.Capability.Reference;
                builder.Services.AddScoped<IOperatorNodeExecutor>(services =>
                    services.GetRequiredService<OperatorBuiltInExecutorSet>().Executors.Single(item =>
                        item.Capability.Reference == reference));
            }
            builder.Services.AddScoped(services => new OperatorClassificationExecutionOptions(
                TimeSpan.FromMilliseconds(services.GetRequiredService<IOptionsSnapshot<OperatorBuiltInNodeConfiguration>>()
                    .Value.RegexTimeoutMilliseconds)));
            builder.Services.AddScoped<IOperatorNodeExecutor, OperatorQueryNodeExecutor>();
            builder.Services.AddScoped<IOperatorNodeExecutor, OperatorClassificationMappingExecutor>();
            builder.Services.AddScoped<IOperatorNodeExecutor, OperatorClassificationRuleExecutor>();
            builder.Services.AddScoped<IOperatorNodeExecutor, OperatorClassificationIgnoreExecutor>();
            builder.Services.ConfigureAll<OpenApiOptions>(options => options.AddDocumentTransformer<OperatorOpenApi>());
            return builder;
        }
    }

    extension(WebApplication application)
    {
        public WebApplication UseOperator()
        {
            application.MapGroup("").WithMetadata(new ModuleEndpoint(OperatorModule.Descriptor.Key))
                .MapOperatorEndpoints();
            return application;
        }
    }
}
