using Behind.Common;

namespace Behind.Core.Domain;

public sealed record ContentRestriction(
    string EntityType,
    int MinimumAge)
{
}
