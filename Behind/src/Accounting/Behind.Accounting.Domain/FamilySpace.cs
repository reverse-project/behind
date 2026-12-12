using Behind.Common;

namespace Behind.Accounting.Domain;

public sealed record FamilySpace
{
    internal const FamilyPermissions AllPermissions =
        FamilyPermissions.ViewExpenses | FamilyPermissions.CreateExpenses | FamilyPermissions.EditOwnExpenses
        | FamilyPermissions.EditAnyExpenses | FamilyPermissions.ManageCategories;

    public VersionedKey<Guid> Id { get; }

    [Sensible]
    public Guid OwnerId { get; }

    [Sensible]
    public string Name { get; }

    public FamilySpace(Guid ownerId, string name)
        : this(new VersionedKey<Guid>(Guid.CreateVersion7()), ownerId, name)
    {
    }

    private FamilySpace(VersionedKey<Guid> id, Guid ownerId, string name)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("An owner is required.", nameof(ownerId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Id = id;
        OwnerId = ownerId;
        Name = name.Trim();
    }

    public static FamilySpace FromPersistence(VersionedKey<Guid> id, Guid ownerId, string name)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (id.Key == Guid.Empty || id.Version <= 0)
        {
            throw new ArgumentException("A persisted space requires a key and version.", nameof(id));
        }

        return new FamilySpace(id, ownerId, name);
    }

    public bool IsOwner(Guid userId) => userId != Guid.Empty && userId == OwnerId;

    public FamilyMembership AddMember(Guid actorId, Guid userId, FamilyPermissions permissions = FamilyPermissions.None)
    {
        EnsureOwner(actorId);

        if (userId == Guid.Empty || userId == OwnerId)
        {
            throw new ArgumentException("A distinct family member is required.", nameof(userId));
        }

        return new FamilyMembership(
            new VersionedKey<Guid>(Guid.CreateVersion7()),
            Id.Key,
            userId,
            permissions);
    }

    public FamilyMembership ChangeMemberPermissions(
        Guid actorId, FamilyMembership membership, FamilyPermissions permissions)
    {
        EnsureOwner(actorId);
        ArgumentNullException.ThrowIfNull(membership);
        if (membership.FamilySpaceId != Id.Key || membership.UserId == OwnerId)
        {
            throw new ArgumentException("The permission assignment does not belong to this family space.", nameof(membership));
        }

        return membership.WithPermissions(permissions);
    }

    public ExpenseCategory AddCategory(
        Guid actorId,
        Option<FamilyMembership> membership,
        string name)
    {
        EnsurePermission(actorId, membership, FamilyPermissions.ManageCategories);

        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new ExpenseCategory(
            new VersionedKey<Guid>(Guid.CreateVersion7()),
            Id.Key,
            name);
    }

    public ExpenseCategory ChangeCategory(
        Guid actorId,
        Option<FamilyMembership> membership,
        ExpenseCategory category,
        string name)
    {
        EnsurePermission(actorId, membership, FamilyPermissions.ManageCategories);

        ArgumentNullException.ThrowIfNull(category);

        if (category.FamilySpaceId != Id.Key)
        {
            throw new ArgumentException("The category does not belong to this family space.", nameof(category));
        }

        return category.WithName(name);
    }

    public Expense AddExpense(
        Guid actorId,
        Option<FamilyMembership> membership,
        ExpenseCategory category,
        long amountMinorUnits,
        CurrencyCode currency,
        DateOnly date,
        string description)
    {
        EnsurePermission(actorId, membership, FamilyPermissions.CreateExpenses);

        ArgumentNullException.ThrowIfNull(category);

        if (category.FamilySpaceId != Id.Key)
        {
            throw new ArgumentException("The category does not belong to this family space.", nameof(category));
        }

        return new Expense(
            new VersionedKey<Guid>(Guid.CreateVersion7(), 1),
            Id.Key,
            category.Id.Key,
            actorId,
            amountMinorUnits,
            currency,
            date,
            description);
    }

    public Expense ChangeExpense(
        Guid actorId,
        Option<FamilyMembership> membership,
        Expense expense,
        ExpenseCategory category,
        long amountMinorUnits,
        CurrencyCode currency,
        DateOnly date,
        string description)
    {
        ArgumentNullException.ThrowIfNull(expense);
        ArgumentNullException.ThrowIfNull(category);

        if (expense.FamilySpaceId != Id.Key || category.FamilySpaceId != Id.Key)
        {
            throw new ArgumentException("The expense and category must belong to this family space.");
        }

        if (!HasPermission(actorId, FamilyPermissions.EditAnyExpenses, membership)
            && !(expense.CreatedById == actorId && HasPermission(actorId, FamilyPermissions.EditOwnExpenses, membership)))
        {
            throw new UnauthorizedAccessException("Only authorized members can edit this expense.");
        }

        if (expense.Id.Version <= 0)
        {
            throw new ArgumentException("The caller-observed expense version is required.", nameof(expense));
        }

        return expense.With(
            expense.Id.Version + 1,
            category.Id.Key,
            amountMinorUnits,
            currency,
            date,
            description);
    }

    public bool IsParticipant(Guid userId, Option<FamilyMembership> membership)
    {
        if (userId == Guid.Empty)
        {
            return false;
        }

        if (IsOwner(userId))
        {
            return true;
        }

        return membership.Match(
            () => false,
            value => value.FamilySpaceId == Id.Key
                && value.UserId == userId);
    }

    public bool HasPermission(Guid userId, FamilyPermissions permission, Option<FamilyMembership> membership)
    {
        if (permission == FamilyPermissions.None || !Enum.IsDefined(permission) || !IsParticipant(userId, membership))
        {
            return false;
        }

        return IsOwner(userId) || membership.Match(
            () => false,
            value => (value.Permissions & permission) == permission);
    }

    private void EnsureOwner(Guid actorId)
    {
        if (!IsOwner(actorId))
        {
            throw new UnauthorizedAccessException("Only the owner can manage family memberships.");
        }
    }

    private void EnsurePermission(Guid actorId, Option<FamilyMembership> membership, FamilyPermissions permission)
    {
        if (!HasPermission(actorId, permission, membership))
        {
            throw new UnauthorizedAccessException("The family permission is required.");
        }
    }

    internal static void ValidatePermissions(FamilyPermissions permissions)
    {
        if ((permissions & ~AllPermissions) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(permissions));
        }
    }
}
