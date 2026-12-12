using Behind.Accounting.Domain;
using Behind.Common;
using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;
using System.Data.Common;

namespace Behind.Accounting.Database;

public sealed class FamilySpaceStore(IAccountingContext context)
{
    public async Task<FamilySpace?> FindSpace(Guid spaceId, CancellationToken cancellationToken = default)
    {
        var row = await context.FamilySpaces.OfKey(spaceId).LatestOf(context.FamilySpaces)
            .Select(space => new
            {
                Key = EF.Property<Guid>(space, VersionedColumns.Key),
                Version = EF.Property<long>(space, VersionedColumns.Version),
                space.OwnerId,
                space.Name
            }).SingleOrDefaultAsync(cancellationToken);

        return row is null ? null : FamilySpace.FromPersistence(new(row.Key, row.Version), row.OwnerId, row.Name);
    }

    public async Task<FamilyMembership?> FindMembership(
        Guid spaceId, Guid userId, CancellationToken cancellationToken = default)
    {
        var row = await context.FamilyPermissions.LatestOf(context.FamilyPermissions)
            .Where(assignment => assignment.FamilySpaceId == spaceId && assignment.UserId == userId)
            .Select(assignment => new
            {
                Key = EF.Property<Guid>(assignment, VersionedColumns.Key),
                Version = EF.Property<long>(assignment, VersionedColumns.Version),
                assignment.FamilySpaceId,
                assignment.UserId,
                assignment.Permissions
            }).SingleOrDefaultAsync(cancellationToken);

        return row is null ? null : FamilyMembership.FromPersistence(
            new(row.Key, row.Version), row.FamilySpaceId, row.UserId, row.Permissions);
    }

    public async Task<FamilySpace> CreateSpace(FamilySpace space, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(space);
        if (space.Id.Version != 0)
        {
            throw new ArgumentException("Only a new space can be created.", nameof(space));
        }

        var row = new FamilySpaceRow(space.OwnerId, space.Name);
        context.FamilySpaces.Add(row);
        context.Context.Entry(row).StampVersionedKey(space.Id.Key, 1);
        await context.Context.SaveChangesAsync(cancellationToken);
        return FamilySpace.FromPersistence(new(space.Id.Key, 1), space.OwnerId, space.Name);
    }

    public async Task<MembershipSaveResult> SaveMembership(
        FamilyMembership membership, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(membership);
        if (membership.Id.Version < 0)
        {
            throw new ArgumentException("The assignment version cannot be negative.", nameof(membership));
        }

        var ownsTransaction = context.Context.Database.CurrentTransaction is null;
        if (ownsTransaction && context.Context.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException("Save pending changes before saving a permission assignment.");
        }

        await using var transaction = ownsTransaction
            ? await context.Context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        try
        {
            var space = await FindSpace(membership.FamilySpaceId, cancellationToken);
            if (space is null)
            {
                return MembershipSaveResult.SpaceNotFound;
            }

            if (space.OwnerId == membership.UserId)
            {
                throw new ArgumentException("The owner cannot have a permission assignment.", nameof(membership));
            }

            var current = await FindMembership(membership.FamilySpaceId, membership.UserId, cancellationToken);
            if (current is null ? membership.Id.Version != 0
                : current.Id != membership.Id)
            {
                return MembershipSaveResult.VersionConflict;
            }

            var row = new FamilyPermissionRow(membership.FamilySpaceId, membership.UserId, membership.Permissions);
            context.FamilyPermissions.Add(row);
            context.Context.Entry(row).StampVersionedKey(membership.Id.Key, membership.Id.Version + 1);
            await context.Context.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return MembershipSaveResult.Saved;
        }
        catch (Exception exception) when (transaction is not null && IsWriteConflict(exception))
        {
            context.Context.ChangeTracker.Clear();
            return MembershipSaveResult.VersionConflict;
        }
    }

    private static bool IsWriteConflict(Exception exception) =>
        UniqueConstraintViolation.Matches(exception, "PK_AccountingFamilyPermissions",
            "AccountingFamilyPermissions.Key, AccountingFamilyPermissions.Version")
        || UniqueConstraintViolation.Matches(exception, "IX_AccountingFamilyPermissions_FamilySpaceId_UserId_Version",
            "AccountingFamilyPermissions.FamilySpaceId, AccountingFamilyPermissions.UserId, AccountingFamilyPermissions.Version")
        || exception is DbException { SqlState: "40001" }
        || exception is DbUpdateException { InnerException: DbException { SqlState: "40001" } };
}

public enum MembershipSaveResult
{
    Saved,
    SpaceNotFound,
    VersionConflict
}
