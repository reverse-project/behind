using Behind.Common.Modules;
using Behind.Contact.Database;
using Behind.Contact.Database.Sqlite;
using Behind.Contact.Database.Postgres;
using Behind.Contact.WebApi;
using Behind.Core.Database.Migrator;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Sqlite;
using Behind.Core.Database;
using Behind.Core.WebApi;
using Behind.Common.Database.Modules;
using Behind.DatabaseMigrator.WebApi;
using Behind.Forum.Database;
using Behind.Forum.Database.Sqlite;
using Behind.Forum.Database.Postgres;
using Behind.Forum.WebApi;
using Behind.FanSub.WebApi;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Database.Postgres;
using Behind.MarkdownViewer.WebApi;
using Behind.Sites.BehindDotHu.Database.Postgres;
using Behind.Sites.BehindDotHu.Database.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Behind.Sites.BehindDotHu.Database.Migrator;

public static class HostApplicationBuilderExtensions
{
    extension(HostApplicationBuilder builder)
    {
        public HostApplicationBuilder AddBehindDotHuMigrator()
        {
            builder.Services
                .AddScoped<IModuleUsers, UserProfiles>()
                .AddModule(CoreModule.Descriptor)
                .AddModule(DatabaseMigratorModule.Descriptor)
                .AddModule(ContactModule.Descriptor)
                .AddContactDatabase()
                .AddModule(ForumModule.Descriptor)
                .AddForumDatabase()
                .AddModule(MarkdownViewerModule.Descriptor)
                .AddModule(FanSubModule.Descriptor)
                .AddFanSubDatabase();

            return builder.AddMigrator((database, host) =>
            {
                database.Register<BehindDotHuContextSqlite, BehindDotHuContextPostgres>(host);
                database.RegisterSqliteModule<ContactContextSqlite>(host, ContactModule.Descriptor);
                database.RegisterPostgresModule<ContactContextPostgres>(host, ContactModule.Descriptor);
                database.RegisterSqliteModule<ForumContextSqlite>(host, ForumModule.Descriptor);
                database.RegisterPostgresModule<ForumContextPostgres>(host, ForumModule.Descriptor);
                database.RegisterSqliteModule<FanSubContextSqlite>(host, FanSubModule.Descriptor);
                database.RegisterPostgresModule<FanSubContextPostgres>(host, FanSubModule.Descriptor);

                return host;
            });
        }
    }
}
