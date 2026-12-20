using Behind.Common.Configuration;
using Behind.Common.Modules;
using Behind.DatabaseMigrator.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.DatabaseMigrator.WebApi;

public static class DatabaseMigratorWebApiExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddDatabaseMigrator()
        {
            builder.AddReloadableJsonFile("databasemigrator.json", true);
            builder.Services.AddOptions<DatabaseMigratorConfiguration>()
                .Bind(builder.Configuration.GetSection(DatabaseMigratorConfiguration.SectionName));
            builder.Services.AddModule(DatabaseMigratorModule.Descriptor);
            builder.Services.AddSingleton<DatabaseMigrationService>();
            builder.Services.AddHostedService(provider =>
                provider.GetRequiredService<DatabaseMigrationService>());

            return builder;
        }
    }

    extension(WebApplication application)
    {
        public WebApplication UseDatabaseMigrator()
        {
            var service = application.Services.GetRequiredService<DatabaseMigrationService>();
            application.MapDatabaseMigratorEndpoints(service);
            return application;
        }
    }
}
