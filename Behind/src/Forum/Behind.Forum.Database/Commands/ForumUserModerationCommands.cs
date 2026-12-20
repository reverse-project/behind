using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Forum.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Forum.Database.Commands;

public sealed class ForumUserModerationCommands(IForumContext context, IModuleUsers users)
    : VersionedCommands<ForumUserModeration, ForumUserModeration>(context)
{
    private Guid _userId;

    protected override ForumUserModeration Build(ForumUserModeration draft)
    {
        var entity = draft;
        Database.Entry(entity).Property<Guid>("UserId").CurrentValue = _userId;
        return entity;
    }

    protected override async Task<Option<string>> Validate(Guid key, ForumUserModeration draft, CancellationToken cancellationToken)
    {
        _userId = key;
        return !Enum.IsDefined(draft.Moderation) || (await users.Find([key], cancellationToken)).Count == 0
            ? Some("unknownUser")
            : None;
    }
}
