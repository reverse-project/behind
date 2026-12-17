using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain;

public sealed record WallOfShameEntry(User User, Option<DateTimeOffset> Expires, Reason Reason, User GivenBy)
{
    public WallOfShameEntry(Reason Reason) : this(new GuestUser(None), None, Reason, new GuestUser(None))
    {
    }
}