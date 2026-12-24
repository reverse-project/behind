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
using Behind.Core.WebApi.Layouts;
using Behind.Forum.WebApi;
using Behind.FanSub.WebApi;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Database.Postgres;
using Behind.Forum.Database.Sqlite;
using Behind.Forum.Database.Postgres;
using Behind.MarkdownViewer.WebApi;
using Behind.Sites.BehindDotHu.Database.Postgres;
using Behind.Sites.BehindDotHu.Database.Sqlite;
using Scalar.AspNetCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Behind.Sites.BehindDotHu;

[ExcludeFromCodeCoverage]
public static class WebApiExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddBehindDotHu() => builder
            .AddSerilog()
            .AddOpenTelemetry()
            .AddCore()
            .AddBehindDotHuDatabase()
            .AddBehindDotHuLayout()
            .AddContact()
            .AddForum()
            .AddMarkdownViewer()
            .AddFanSub();

        WebApplicationBuilder AddBehindDotHuLayout()
        {
            builder.Services.Replace(ServiceDescriptor.Singleton<ILayoutService, BehindDotHuLayoutService>());
            return builder;
        }

        WebApplicationBuilder AddBehindDotHuDatabase()
        {
            var database = builder.Configuration
                .GetSection(DatabaseConfiguration.SectionName)
                .GetOptionAware<DatabaseConfiguration>().GetOrElse(new DatabaseConfiguration());
            database.RegisterSqlite<BehindDotHuContextSqlite>(builder);
            database.RegisterPostgres<BehindDotHuContextPostgres>(builder);
            database.RegisterSqliteModule<ContactContextSqlite>(builder, ContactModule.Descriptor);
            database.RegisterPostgresModule<ContactContextPostgres>(builder, ContactModule.Descriptor);
            database.RegisterSqliteModule<ForumContextSqlite>(builder, ForumModule.Descriptor);
            database.RegisterPostgresModule<ForumContextPostgres>(builder, ForumModule.Descriptor);
            database.RegisterSqliteModule<FanSubContextSqlite>(builder, FanSubModule.Descriptor);
            database.RegisterPostgresModule<FanSubContextPostgres>(builder, FanSubModule.Descriptor);

            return builder;
        }
    }
    
    extension(WebApplication application)
    {
        public WebApplication UseBehindDotHu()
        {
            application.UseCore();
            application.UseContact();
            application.UseForum();
            application.UseMarkdownViewer();
            application.UseFanSub();
            application.MapScalarApiReference();
            
            return application;
        }
    }
}
