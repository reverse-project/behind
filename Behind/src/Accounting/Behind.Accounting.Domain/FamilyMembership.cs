using Behind.Common;

namespace Behind.Accounting.Domain;

public sealed record FamilyMembership
{
    public VersionedKey<Guid> Id { get; }

    public Guid FamilySpaceId { get; }

    [Sensible]
    public Guid UserId { get; }

    public FamilyPermissions Permissions { get; }

    internal FamilyMembership(
        VersionedKey<Guid> id,
        Guid familySpaceId,
        Guid userId,
        FamilyPermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (familySpaceId == Guid.Empty)
        {
            throw new ArgumentException("A family space is required.", nameof(familySpaceId));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("A user is required.", nameof(userId));
        }

        FamilySpace.ValidatePermissions(permissions);
        Id = id;
        FamilySpaceId = familySpaceId;
        UserId = userId;
        Permissions = permissions;
    }

    internal FamilyMembership WithPermissions(FamilyPermissions permissions) =>
        new(Id, FamilySpaceId, UserId, permissions);

    public static FamilyMembership FromPersistence(
        VersionedKey<Guid> id, Guid familySpaceId, Guid userId, FamilyPermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (id.Key == Guid.Empty || id.Version <= 0)
        {
            throw new ArgumentException("A persisted assignment requires a key and version.", nameof(id));
        }

        return new FamilyMembership(id, familySpaceId, userId, permissions);
    }
}
