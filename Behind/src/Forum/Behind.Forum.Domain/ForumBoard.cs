using Behind.Common;
using Behind.Forum.Common;

namespace Behind.Forum.Domain;

public sealed record ForumBoard(string Name, string Description, ModerationMode? Moderation)
{
    public Option<ForumBoardCategory> Category { get; init; }
}
