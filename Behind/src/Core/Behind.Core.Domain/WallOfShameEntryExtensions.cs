using Behind.Common;

namespace Behind.Core.Domain;

public static class WallOfShameEntryExtensions
{
    extension(WallOfShameEntry wallOfShameEntry)
    {
        public WallOfShameEntry WithUser(User user) =>
            wallOfShameEntry with { User = user };

        public WallOfShameEntry WithExpires(Option<DateTimeOffset> expires) =>
            wallOfShameEntry with { Expires = expires };

        public WallOfShameEntry WithGivenBy(User givenBy) =>
            wallOfShameEntry with { GivenBy = givenBy };
    }
}
