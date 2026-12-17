using Behind.Common;
using Behind.Forum.Common;

namespace Behind.Forum.Domain;

public static class ModerationExtensions
{
    extension(ForumSettings settings)
    {
        public PublicationState InitialState(Option<ModerationMode> board, Option<ModerationMode> user)
        {
            var mode = settings.Moderation;
            if (settings.AllowBoardOverrides)
            {
                mode = board.Match(() => mode, value => value);
            }
            if (settings.AllowUserOverrides)
            {
                mode = user.Match(() => mode, value => value);
            }

            return mode == ModerationMode.Pre ? PublicationState.Pending : PublicationState.Published;
        }
    }
}
