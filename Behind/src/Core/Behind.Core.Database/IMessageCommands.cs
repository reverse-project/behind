using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Domain;

namespace Behind.Core.Database;

public interface IMessageCommands : IVersionedCommands<IMessageCommands.MessageDraft>
{
    public sealed record MessageDraft(
        string Name,
        string Title,
        string Content,
        MessageLevel Level,
        Option<DateTimeOffset> StartsAt,
        Option<DateTimeOffset> EndsAt);
}
