using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Forum.Database.Commands;
using Behind.Forum.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Forum.Database;

public static class ForumDatabaseExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddForumDatabase() =>
            services.AddModuleContext<IForumContext>()
            .AddScoped<IVersionedCommands<ForumBoardCategory>, ForumBoardCategoryCommands>()
            .AddScoped<ForumBoardCommands>()
            .AddScoped<IVersionedCommands<ForumBoard>>(provider => provider.GetRequiredService<ForumBoardCommands>())
            .AddScoped<ForumPostCommands>()
            .AddScoped<IVersionedCommands<ForumPost>>(provider => provider.GetRequiredService<ForumPostCommands>())
                .AddScoped<IVersionedCommands<ForumUserModeration>, ForumUserModerationCommands>()
                .AddScoped<ForumQueries>()
                .AddScoped<IAuditLabelSource, ForumAuditLabelSource>();
    }
}
