using System.Text.Json;
using Behind.Common.Modules;
using Behind.Forum.Common;
using Behind.Forum.Database.Aggregates;
using Behind.Forum.Database.Postgres;
using Behind.Forum.Database.Sqlite;
using Behind.Forum.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Forum.WebApi;

public static class ForumModule
{
    public static ModuleDescriptor Descriptor { get; } = new(ForumNames.Key, ForumNames.Name)
    {
        GrantAreas =
        [
            new ModuleGrantArea("Forum", ModuleAudience.Everyone),
            new ModuleGrantArea("ForumModeration", ModuleAudience.Administration)
        ],
        MenuItems =
        [
            new ModuleMenuItem(new Guid("a6f5bf88-13a3-4ee3-bc4c-f0f54d715d36"), "Forum", "#/forum", 90)
        ],
        AdministrationPages =
        [
            new ModuleAdministrationPage("forum.manage", "fa-comments", "#/manage/forum", ForumNames.Manage),
            new ModuleAdministrationPage("forum.moderation", "fa-shield", "#/manage/forum", ForumNames.Moderate)
        ],
        Routes =
        [
            new ModuleRoute("#/forum", "modules/forum/controllers/forum"),
            new ModuleRoute("#/manage/forum", "modules/forum/controllers/forummanager")
        ],
        Widgets =
        [
            new ModuleWidget("forum.posts", "widgets.forumPosts", "modules/forum/models/widgets"),
            new ModuleWidget("forum.stats", "widgets.forumStats", "modules/forum/models/widgets")
        ],
        ConfigurationFiles = ["forum.json"],
        ConfigurationFields =
        [
            new("forum.json", "Forum:Moderation", JsonSerializer.SerializeToElement(new ForumSettings().Moderation),
                value => value.ValueKind == JsonValueKind.String
                    && Enum.TryParse<ModerationMode>(value.GetString(), out var mode)
                    && Enum.IsDefined(mode)),
            new("forum.json", "Forum:AllowBoardOverrides", JsonSerializer.SerializeToElement(new ForumSettings().AllowBoardOverrides),
                value => value.ValueKind is JsonValueKind.True or JsonValueKind.False),
            new("forum.json", "Forum:AllowUserOverrides", JsonSerializer.SerializeToElement(new ForumSettings().AllowUserOverrides),
                value => value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        ],
        Frontend = new ModuleFrontend(typeof(ForumModule).Assembly, ["modules/forum/css/forum.css"]),
        Database = new ModuleDatabase(typeof(ForumBoardConfiguration).Assembly)
        {
            SqliteContext = Some(typeof(ForumContextSqlite)),
            PostgresContext = Some(typeof(ForumContextPostgres)),
            ContentRestrictedEntities = [typeof(ForumBoardCategory), typeof(ForumBoard), typeof(ForumPost)],
            ContentLocaleEditPolicies = new Dictionary<string, string>
            {
                [nameof(ForumBoardCategory)] = ForumNames.Manage,
                [nameof(ForumBoard)] = ForumNames.Manage
            },
            SoftDeletedEntities = [typeof(ForumBoardCategory), typeof(ForumBoard), typeof(ForumPost), typeof(ForumUserModeration)]
        }
    };
}
