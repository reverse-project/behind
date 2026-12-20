using Behind.Contact.Domain;

namespace Behind.Contact.Database;

public sealed record ContactRequestRow(
    Guid Key,
    long Version,
    ContactRequest Entity,
    Guid FormId,
    Guid? ReadBy);
