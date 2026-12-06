using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using Behind.Common;
using Behind.Common.Database;
using Behind.Operator.Common;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.Database.Commands;

public abstract record OperatorDataSaveResult
{
    public sealed record Saved(VersionedKey<Guid> Id, bool Changed) : OperatorDataSaveResult;
    public sealed record Invalid : OperatorDataSaveResult;
    public sealed record NotFound : OperatorDataSaveResult;
    public sealed record Conflict : OperatorDataSaveResult;
}

public sealed record OperatorDataSnapshot(
    VersionedKey<Guid> Id,
    VersionedKey<Guid> ModelId,
    [property: Sensible] ImmutableDictionary<string, OperatorValue> Values)
{
    public override string ToString() => nameof(OperatorDataSnapshot);
}

public abstract record OperatorDataReadResult
{
    public sealed record Found(OperatorDataSnapshot Record) : OperatorDataReadResult;
    public sealed record Invalid : OperatorDataReadResult;
    public sealed record NotFound : OperatorDataReadResult;
}

public sealed class OperatorDataCommands(IOperatorContext context, IOperatorDataStorage storage)
    : OperatorRevisionCommands<OperatorDataRecord>(context, "OperatorDataRecords")
{
    public async Task<OperatorDataSaveResult> Save(
        VersionedKey<Guid> modelId, ImmutableDictionary<string, OperatorValue> values,
        CancellationToken cancellationToken = default, long? expectedVersion = null, Guid? expectedKey = null)
    {
        if (modelId is null || modelId.Key == Guid.Empty || modelId.Version < 1 || values is null)
        {
            return new OperatorDataSaveResult.Invalid();
        }
        if (expectedVersion < 0 || expectedVersion is null && expectedKey is not null
            || expectedVersion == 0 && expectedKey is not null
            || expectedVersion > 0 && (expectedKey is null || expectedKey == Guid.Empty))
        {
            return new OperatorDataSaveResult.Invalid();
        }

        await using var transaction = Context.Context.Database.CurrentTransaction is null
            ? await Context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        try
        {
            var entity = await Context.InDeletionState(Context.OperatorEntities, DeletionState.Active)
                .OfVersion(modelId).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            if (entity?.Document.Definition is not OperatorDataModelDefinition definition)
            {
                return new OperatorDataSaveResult.NotFound();
            }
            var model = new OperatorDataModel(modelId, entity.Document.Name, definition.Fields);
            var keyRecord = await Context.OperatorDataKeys.SingleOrDefaultAsync(
                item => item.ModelKey == modelId.Key, cancellationToken);
            byte[] key;
            if (keyRecord is null)
            {
                using var includeDeleted = Context.SoftDelete.IncludeDeleted();
                if (await Context.OperatorDataRecords.AnyAsync(item => item.ModelKey == modelId.Key, cancellationToken))
                {
                    throw new InvalidOperationException("The Operator dataset fingerprint key is missing.");
                }
                key = RandomNumberGenerator.GetBytes(32);
            }
            else
            {
                key = storage.UnprotectKey(modelId.Key, keyRecord.ProtectedKey);
            }

            try
            {
                var fingerprintResult = model.Fingerprint(values, key);
                if (!fingerprintResult.IsValid)
                {
                    return new OperatorDataSaveResult.Invalid();
                }
                var fingerprints = fingerprintResult.Match(_ => throw new InvalidOperationException(), value => value);
                OperatorDataRecord? latest;
                using (Context.SoftDelete.IncludeDeleted())
                {
                    latest = await Context.OperatorDataRecords
                        .Where(item => item.ModelKey == modelId.Key && item.IdentityFingerprint == fingerprints.Identity)
                        .OrderByDescending(item => EF.Property<long>(item, VersionedColumns.Version))
                        .FirstOrDefaultAsync(cancellationToken);
                }
                VersionedKey<Guid> id;
                if (latest is null)
                {
                    if (expectedVersion > 0)
                    {
                        return new OperatorDataSaveResult.Conflict();
                    }
                    id = new VersionedKey<Guid>(Guid.NewGuid(), 1);
                }
                else
                {
                    var previousId = Context.Context.Entry(latest).VersionedId;
                    if (expectedVersion == 0 || expectedVersion > 0
                        && (previousId.Version != expectedVersion || previousId.Key != expectedKey))
                    {
                        return new OperatorDataSaveResult.Conflict();
                    }
                    if (!await Context.InDeletionState(Context.OperatorDataRecords, DeletionState.Active)
                            .OfKey(previousId.Key).AnyAsync(cancellationToken))
                    {
                        return new OperatorDataSaveResult.Conflict();
                    }
                    await ReadVerified(latest, previousId, key, cancellationToken);
                    if (latest.DataFingerprint == fingerprints.Data)
                    {
                        return new OperatorDataSaveResult.Saved(previousId, false);
                    }
                    if (previousId.Version == long.MaxValue)
                    {
                        return new OperatorDataSaveResult.Conflict();
                    }
                    id = previousId with { Version = previousId.Version + 1 };
                }

                if (keyRecord is null)
                {
                    Context.OperatorDataKeys.Add(new OperatorDataKey(modelId.Key, storage.ProtectKey(modelId.Key, key)));
                }
                var record = new OperatorDataRecord(modelId.Key, modelId.Version,
                    fingerprints.Identity, fingerprints.Data, storage.ProtectValues(id, modelId, values));
                Context.OperatorDataRecords.Add(record);
                Context.Context.Entry(record).StampVersionedKey(id.Key, id.Version);
                await Context.Context.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                return new OperatorDataSaveResult.Saved(id, true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        catch (Exception exception) when (
            UniqueConstraintViolation.Matches(exception, "PK_OperatorDataKeys", "OperatorDataKeys.ModelKey")
            || UniqueConstraintViolation.Matches(exception, "PK_OperatorDataRecords", "OperatorDataRecords.Key, OperatorDataRecords.Version")
            || UniqueConstraintViolation.Matches(exception, "UX_OperatorDataIdentityRevision",
                "OperatorDataRecords.ModelKey, OperatorDataRecords.IdentityFingerprint, OperatorDataRecords.Version")
            || exception is DbException { SqlState: "40001" }
            || exception is DbUpdateException { InnerException: DbException { SqlState: "40001" } })
        {
            Context.Context.ChangeTracker.Clear();
            return new OperatorDataSaveResult.Conflict();
        }
    }

    public async Task<OperatorDataReadResult> Find(
        VersionedKey<Guid> modelId, ImmutableDictionary<string, OperatorValue> identifiers,
        CancellationToken cancellationToken = default)
    {
        if (modelId is null || modelId.Key == Guid.Empty || modelId.Version < 1 || identifiers is null)
        {
            return new OperatorDataReadResult.Invalid();
        }
        await using var transaction = Context.Context.Database.CurrentTransaction is null
            ? await Context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var entity = await Context.InDeletionState(Context.OperatorEntities, DeletionState.Active)
            .OfVersion(modelId).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (entity?.Document.Definition is not OperatorDataModelDefinition definition)
        {
            return new OperatorDataReadResult.NotFound();
        }
        var model = new OperatorDataModel(modelId, entity.Document.Name, definition.Fields);
        if (!model.ValidateIdentifiers(identifiers).IsValid)
        {
            return new OperatorDataReadResult.Invalid();
        }
        var keyRecord = await Context.OperatorDataKeys.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ModelKey == modelId.Key, cancellationToken);
        if (keyRecord is null)
        {
            using var includeDeleted = Context.SoftDelete.IncludeDeleted();
            if (await Context.OperatorDataRecords.AnyAsync(item => item.ModelKey == modelId.Key, cancellationToken))
            {
                throw new InvalidOperationException("The Operator dataset fingerprint key is missing.");
            }
            return new OperatorDataReadResult.NotFound();
        }
        var key = storage.UnprotectKey(modelId.Key, keyRecord.ProtectedKey);
        try
        {
            var fingerprint = model.FingerprintIdentity(identifiers, key);
            if (!fingerprint.IsValid)
            {
                return new OperatorDataReadResult.Invalid();
            }
            var identity = fingerprint.Match(_ => throw new InvalidOperationException(), value => value);
            var record = await Context.InDeletionState(Context.OperatorDataRecords, DeletionState.Active)
                .Where(item => item.ModelKey == modelId.Key && item.IdentityFingerprint == identity)
                .OrderByDescending(item => EF.Property<long>(item, VersionedColumns.Version))
                .FirstOrDefaultAsync(cancellationToken);
            if (record is null)
            {
                return new OperatorDataReadResult.NotFound();
            }
            var snapshot = await ReadVerified(record, Context.Context.Entry(record).VersionedId, key, cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return new OperatorDataReadResult.Found(snapshot);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public async Task<OperatorDataReadResult> Get(VersionedKey<Guid> id, CancellationToken cancellationToken = default)
    {
        if (id is null || id.Key == Guid.Empty || id.Version < 1)
        {
            return new OperatorDataReadResult.Invalid();
        }
        await using var transaction = Context.Context.Database.CurrentTransaction is null
            ? await Context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var record = await Context.InDeletionState(Context.OperatorDataRecords, DeletionState.Active)
            .OfVersion(id).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (record is null)
        {
            return new OperatorDataReadResult.NotFound();
        }
        var keyRecord = await Context.OperatorDataKeys.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ModelKey == record.ModelKey, cancellationToken)
            ?? throw new InvalidOperationException("The Operator dataset fingerprint key is missing.");
        var key = storage.UnprotectKey(record.ModelKey, keyRecord.ProtectedKey);
        try
        {
            var snapshot = await ReadVerified(record, id, key, cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return new OperatorDataReadResult.Found(snapshot);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private async Task<OperatorDataSnapshot> ReadVerified(
        OperatorDataRecord record, VersionedKey<Guid> id, byte[] key, CancellationToken cancellationToken)
    {
        var modelId = new VersionedKey<Guid>(record.ModelKey, record.ModelVersion);
        OperatorEntityRecord? entity;
        using (Context.SoftDelete.IncludeDeleted())
        {
            entity = await Context.OperatorEntities.OfVersion(modelId).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        }
        if (entity?.Document.Definition is not OperatorDataModelDefinition definition)
        {
            throw new InvalidDataException("The Operator data record schema is unavailable.");
        }
        var values = storage.UnprotectValues(id, modelId, record.ProtectedValues);
        var fingerprints = new OperatorDataModel(modelId, entity.Document.Name, definition.Fields).Fingerprint(values, key);
        if (!fingerprints.IsValid || !fingerprints.Match(_ => false, value =>
                value.Identity == record.IdentityFingerprint && value.Data == record.DataFingerprint))
        {
            throw new InvalidDataException("The Operator data record fingerprints do not match its values.");
        }
        return new OperatorDataSnapshot(id, modelId, values);
    }
}
