using Behind.Common;

namespace Behind.Accounting.Domain;

public sealed record ExpenseCategory
{
    public VersionedKey<Guid> Id { get; }

    public Guid FamilySpaceId { get; }

    [Sensible]
    public string Name { get; }

    internal ExpenseCategory(
        VersionedKey<Guid> id,
        Guid familySpaceId,
        string name)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (familySpaceId == Guid.Empty)
        {
            throw new ArgumentException("A family space is required.", nameof(familySpaceId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Id = id;
        FamilySpaceId = familySpaceId;
        Name = name.Trim();
    }

    internal ExpenseCategory WithName(string name) =>
        new(Id, FamilySpaceId, name);
}
