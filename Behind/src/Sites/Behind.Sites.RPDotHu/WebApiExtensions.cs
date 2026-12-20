using System.Diagnostics.CodeAnalysis;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Logging;
using Behind.Common.WebApi;
using Behind.Contact.WebApi;
using Behind.Contact.Database.Sqlite;
using Behind.Contact.Database.Postgres;
using Behind.Core.Common.Configuration;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Sqlite;
using Behind.Core.WebApi;
using Behind.Sites.RPDotHu.Database.Postgres;
using Behind.Sites.RPDotHu.Database.Sqlite;
using Scalar.AspNetCore;

namespace Behind.Sites.RPDotHu;

[ExcludeFromCodeCoverage]
public static class WebApiExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddRpDotHu() => builder
            .AddSerilog()
            .AddOpenTelemetry()
            .AddCore()
            .AddRpDotHuDatabase()
            .AddContact();

        WebApplicationBuilder AddRpDotHuDatabase()
        {
            var database = builder.Configuration
                .GetSection(DatabaseConfiguration.SectionName)
                .GetOptionAware<DatabaseConfiguration>().GetOrElse(new DatabaseConfiguration());
            database.RegisterSqlite<RpDotHuContextSqlite>(builder);
            database.RegisterPostgres<RpDotHuContextPostgres>(builder);
            database.RegisterSqliteModule<ContactContextSqlite>(builder, ContactModule.Descriptor);
            database.RegisterPostgresModule<ContactContextPostgres>(builder, ContactModule.Descriptor);

            return builder;
        }
    }

    extension(WebApplication application)
    {
        public WebApplication UseRpDotHu()
        {
            application.UseCore();
            application.UseContact();
            application.MapScalarApiReference();

            return application;
        }
    }
}
