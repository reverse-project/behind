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
using Behind.Forum.WebApi;
using Behind.Forum.Database.Sqlite;
using Behind.Forum.Database.Postgres;
using Behind.MarkdownViewer.WebApi;
using Behind.Quotes.WebApi;
using Behind.Quotes.Database.Sqlite;
using Behind.Quotes.Database.Postgres;
using Behind.Sport.WebApi;
using Behind.Sport.Database.Sqlite;
using Behind.Sport.Database.Postgres;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Scalar.AspNetCore;

namespace Behind.Web;

[ExcludeFromCodeCoverage]
public static class WebApiExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddWeb() => builder
            .AddSerilog()
            .AddOpenTelemetry()
            .AddCore()
            .AddWebDatabase()
            .AddContact()
            .AddQuotes()
            .AddSport()
            .AddForum()
            .AddMarkdownViewer();

        WebApplicationBuilder AddWebDatabase()
        {
            var database = builder.Configuration
                .GetSection(DatabaseConfiguration.SectionName)
                .GetOptionAware<DatabaseConfiguration>().GetOrElse(new DatabaseConfiguration());
            database.RegisterSqlite<WebContextSqlite>(builder);
            database.RegisterPostgres<WebContextPostgres>(builder);
            database.RegisterSqliteModule<ContactContextSqlite>(builder, ContactModule.Descriptor);
            database.RegisterPostgresModule<ContactContextPostgres>(builder, ContactModule.Descriptor);
            database.RegisterSqliteModule<ForumContextSqlite>(builder, ForumModule.Descriptor);
            database.RegisterPostgresModule<ForumContextPostgres>(builder, ForumModule.Descriptor);
            database.RegisterSqliteModule<QuotesContextSqlite>(builder, QuotesModule.Descriptor);
            database.RegisterPostgresModule<QuotesContextPostgres>(builder, QuotesModule.Descriptor);
            database.RegisterSqliteModule<SportContextSqlite>(builder, SportModule.Descriptor);
            database.RegisterPostgresModule<SportContextPostgres>(builder, SportModule.Descriptor);

            return builder;
        }
    }
    
    extension(WebApplication application)
    {
        public WebApplication UseWeb()
        {
            application.UseCore();
            application.UseContact();
            application.UseQuotes();
            application.UseSport();
            application.UseForum();
            application.UseMarkdownViewer();
            application.MapScalarApiReference();
            
            return application;
        }
    }
}
