using Behind.Common;

namespace Behind.Quotes.Database;

public sealed record QuoteListing(VersionedKey<Guid> Id, string Text, string Author);
