using Behind.Common;

namespace Behind.Accounting.Database;

public sealed record FamilySpaceRow([property: Sensible] Guid OwnerId, [property: Sensible] string Name);
