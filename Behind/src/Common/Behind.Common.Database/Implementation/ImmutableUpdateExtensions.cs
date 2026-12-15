using System.Collections;
using System.Reflection;
using Behind.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.Database.Implementation;

public static class ImmutableUpdateExtensions
{
    extension(DbContext dbContext)
    {
        public void UpdateImmutable<T>(T modified) where T : class =>
            dbContext.UpdateImmutableCore(modified, () => { });

        private void UpdateImmutableCore<T>(T modified, Action afterAttach) where T : class
        {
            var key = dbContext.GetStableKey(modified);
            var entry = dbContext.Set<T>().Local.FindEntry(key.EntityKey.Properties, key.Values);
            if (entry is null)
            {
                throw new InvalidOperationException("Original entity must be tracked.");
            }

            var collections = CaptureCollections(entry, modified);
            entry.State = EntityState.Detached;
            var references = CaptureReferences(entry);
            var reconciled = dbContext.ReconcileReferences(entry, modified);
            dbContext.Attach(modified);
            dbContext.Entry(modified).State = EntityState.Modified;
            afterAttach();

            foreach (var navigation in entry.Navigations)
            {
                switch (navigation)
                {
                    case CollectionEntry collectionEntry:
                        dbContext.UpdateCapturedCollection(collectionEntry, modified, collections[collectionEntry.Metadata]);
                        break;
                    case ReferenceEntry referenceEntry when !reconciled.Contains(referenceEntry.Metadata):
                        dbContext.UpdateCapturedReference(referenceEntry, modified, references[referenceEntry.Metadata]);
                        break;
                }
            }
        }
        
        public void UpdateImmutable<T>(object[] keyValues, T modified) where T : class
        {
            var entityType = dbContext.Model.FindEntityType(typeof(T))
                             ?? throw new InvalidOperationException($"Entity type {typeof(T).FullName} not found.");

            var primaryKey = entityType.FindPrimaryKey()
                             ?? throw new InvalidOperationException($"Entity type {typeof(T).FullName} has no primary key.");

            if (primaryKey.Properties.Count != keyValues.Length)
            {
                throw new InvalidOperationException(
                    $"Expected {primaryKey.Properties.Count} key values but received {keyValues.Length}.");
            }

            var original = dbContext.Set<T>().Find(keyValues);

            if (original is null)
            {
                throw new InvalidOperationException("Original entity must exist.");
            }

            var entry = dbContext.Entry(original);
            var navigations = entry.Navigations.ToList();
            var collections = CaptureCollections(entry, modified);

            var shadowValues = entityType.GetProperties()
                .Where(property => property.IsShadowProperty() && !property.IsPrimaryKey())
                .ToDictionary(property => property.Name, property => entry.Property(property.Name).CurrentValue);

            entry.State = EntityState.Detached;

            var references = CaptureReferences(entry);
            var reconciled = dbContext.ReconcileReferences(entry, modified);
            dbContext.Attach(modified);

            var modifiedEntry = dbContext.Entry(modified);

            foreach (var (name, value) in shadowValues)
            {
                modifiedEntry.Property(name).CurrentValue = value;
            }

            for (int i = 0; i < primaryKey.Properties.Count; i++)
            {
                modifiedEntry.Property(primaryKey.Properties[i].Name).CurrentValue = keyValues[i];
            }

            modifiedEntry.State = EntityState.Modified;

            foreach (var navigation in navigations)
            {
                switch (navigation)
                {
                    case CollectionEntry collectionEntry:
                        dbContext.UpdateCapturedCollection(collectionEntry, modified, collections[collectionEntry.Metadata]);
                        break;
                    case ReferenceEntry referenceEntry when !reconciled.Contains(referenceEntry.Metadata):
                        dbContext.UpdateCapturedReference(referenceEntry, modified, references[referenceEntry.Metadata]);
                        break;
                }
            }
        }

        private void UpdateCollection(CollectionEntry collectionEntry,
            object modifiedEntity) =>
            dbContext.UpdateCapturedCollection(collectionEntry, modifiedEntity, CaptureCollection(collectionEntry, modifiedEntity));

        private void UpdateCapturedCollection(CollectionEntry collectionEntry, object modifiedEntity, CollectionSnapshot snapshot)
        {
            var collections = snapshot.Original
                .Bind(tracked => snapshot.Modified
                    .Map(modified => (Tracked: tracked, Modified: modified)));
            collections.Match(
                () => { },
                values =>
                {
                    var key = collectionEntry.Metadata.TargetEntityType.FindPrimaryKey();
                    if (key is null)
                    {
                        throw new InvalidOperationException("Unable to determine key properties for collection items.");
                    }

                    if (key.Properties.Any(x => x.IsShadowProperty()))
                    {
                        throw new InvalidOperationException("Cannot update collections with shadow key properties.");
                    }

                    var originalEntries = new Dictionary<CompositeKey, object>();
                    foreach (var item in values.Tracked.OfType<object>())
                    {
                        item.TryGetStableKey(key).Match(
                            () => { },
                            stableKey => originalEntries.Add(stableKey, item));
                    }

                    var updateMethod = GetUpdateImmutableMethod(collectionEntry.Metadata.TargetEntityType.ClrType);
                    var matchedKeys = new HashSet<CompositeKey>();

                    foreach (var modifiedItem in values.Modified.OfType<object>())
                    {
                        modifiedItem.TryGetStableKey(key).Match(
                            () => dbContext.Entry(modifiedItem).State = EntityState.Added,
                            stableKey =>
                            {
                                if (originalEntries.ContainsKey(stableKey))
                                {
                                    matchedKeys.Add(stableKey);
                                    updateMethod.Invoke(null, [dbContext, modifiedItem]);
                                }
                                else
                                {
                                    dbContext.Entry(modifiedItem).State = EntityState.Added;
                                }
                            });
                    }

                    foreach (var itemToRemove in originalEntries
                            .Where(entry => !matchedKeys.Contains(entry.Key))
                            .Select(entry => entry.Value))
                    {
                        dbContext.Remove(itemToRemove);
                    }

                });
        }

        private CompositeKey GetStableKey(object entity) =>
            dbContext.TryGetStableKey(entity).Match(
                () => throw new InvalidOperationException("Entity must have a valid stable key."),
                stableKey => stableKey);

        private HashSet<INavigationBase> ReconcileReferences(EntityEntry entry, object modified)
        {
            var reconciled = new HashSet<INavigationBase>();
            foreach (var reference in entry.References)
            {
                modified.GetNavigationValue(reference.Metadata).Match(
                    () => { },
                    replacement =>
                    {
                        var key = reference.Metadata.TargetEntityType.FindPrimaryKey();
                        if (key is null)
                        {
                            return;
                        }

                        replacement.TryGetStableKey(key).Match(
                            () => { },
                            replacementKey =>
                            {
                                var target = reference.TargetEntry;
                                if (target is { State: not EntityState.Detached } && !ReferenceEquals(target.Entity, replacement)
                                    && target.Entity.TryGetStableKey(key).Match(
                                        () => false,
                                        originalKey => originalKey.Equals(replacementKey)))
                                {
                                    var trackedEntries = dbContext.ChangeTracker.Entries()
                                        .Where(candidate => !ReferenceEquals(candidate.Entity, target.Entity))
                                        .Select(candidate => new TrackedEntrySnapshot(
                                            candidate,
                                            candidate.State,
                                            candidate.References.Select(reference => new TrackedReferenceSnapshot(
                                                reference.Metadata,
                                                reference.CurrentValue.ToOption())).ToArray(),
                                            candidate.Properties.Select(property => new TrackedPropertySnapshot(
                                                property.Metadata.Name,
                                                property.CurrentValue.ToOption(),
                                                CaptureOriginalValue(property),
                                                property.IsModified,
                                                property.IsTemporary)).ToArray()))
                                        .ToArray();
                                    void RestoreTrackedEntries()
                                    {
                                        foreach (var snapshot in trackedEntries.Where(snapshot => snapshot.Entry.State == EntityState.Detached))
                                        {
                                            var primaryKey = snapshot.Entry.Metadata.FindPrimaryKey();
                                            if (primaryKey is not null && dbContext.ChangeTracker.Entries()
                                                .Any(candidate => candidate.Metadata == snapshot.Entry.Metadata
                                                    && primaryKey.Properties.All(property =>
                                                        Equals(candidate.Property(property.Name).CurrentValue,
                                                            snapshot.Entry.Property(property.Name).CurrentValue))))
                                            {
                                                continue;
                                            }

                                            snapshot.Entry.State = snapshot.State;
                                            foreach (var property in snapshot.Properties)
                                            {
                                                var propertyEntry = snapshot.Entry.Property(property.Name);
                                                propertyEntry.CurrentValue = property.CurrentValue.Match(() => (object?)null, value => value);
                                                property.OriginalValue.Match(
                                                    () => { },
                                                    original => propertyEntry.OriginalValue = original.Match(() => (object?)null, value => value));
                                                if (snapshot.State == EntityState.Modified)
                                                {
                                                    propertyEntry.IsModified = property.IsModified;
                                                }
                                                if (property.IsTemporary)
                                                {
                                                    propertyEntry.IsTemporary = true;
                                                }
                                            }
                                        }
                                        foreach (var owner in trackedEntries.Where(snapshot =>
                                                     snapshot.Entry.State is not (EntityState.Detached or EntityState.Deleted)))
                                        {
                                            foreach (var ownerReference in owner.References)
                                            {
                                                var current = owner.Entry.Reference(ownerReference.Metadata.Name);
                                                ownerReference.Value.Match(
                                                    () => { },
                                                    original =>
                                                    {
                                                        if (ReferenceEquals(original, target.Entity)
                                                            && (current.CurrentValue is null || ReferenceEquals(current.CurrentValue, target.Entity))
                                                            && ownerReference.Metadata is INavigation navigation
                                                            && navigation.IsOnDependent
                                                            && navigation.ForeignKey.Properties.Zip(navigation.ForeignKey.PrincipalKey.Properties)
                                                                .All(pair => Equals(owner.Entry.Property(pair.First.Name).CurrentValue,
                                                                    dbContext.Entry(replacement).Property(pair.Second.Name).CurrentValue)))
                                                        {
                                                            current.CurrentValue = replacement;
                                                        }
                                                    });
                                            }
                                        }
                                    }
                                    var updateMethod = GetUpdateImmutableCoreMethod(reference.Metadata.TargetEntityType.ClrType);
                                    updateMethod.Invoke(null, [dbContext, replacement, (Action)RestoreTrackedEntries]);
                                    reconciled.Add(reference.Metadata);
                                    return;
                                }

                                var tracked = dbContext.ChangeTracker.Entries()
                                    .FirstOrDefault(candidate => candidate.Metadata == reference.Metadata.TargetEntityType
                                        && candidate.Entity.TryGetStableKey(key).Match(
                                            () => false,
                                            trackedKey => trackedKey.Equals(replacementKey)));
                                if (tracked is not null && !ReferenceEquals(tracked.Entity, replacement))
                                {
                                    if (reference.Metadata.PropertyInfo is { SetMethod: not null } property)
                                    {
                                        property.SetValue(modified, tracked.Entity);
                                    }
                                    else if (reference.Metadata.FieldInfo is { } field)
                                    {
                                        field.SetValue(modified, tracked.Entity);
                                    }
                                    else
                                    {
                                        throw new InvalidOperationException("Unable to set reference navigation.");
                                    }
                                    reconciled.Add(reference.Metadata);
                                }
                            });
                    });
            }
            return reconciled;
        }

        private Option<CompositeKey> TryGetStableKey(object entity)
        {
            var key = dbContext.Model.FindEntityType(entity.GetType())?.FindPrimaryKey();
            return key is null
                ? throw new InvalidOperationException("Unable to determine primary key for entity.")
                : entity.TryGetStableKey(key);
        }

        private void UpdateReference(ReferenceEntry referenceEntry, object modifiedEntity) =>
            dbContext.UpdateCapturedReference(referenceEntry, modifiedEntity, CaptureReference(referenceEntry));

        private void UpdateCapturedReference(ReferenceEntry referenceEntry, object modifiedEntity, ReferenceSnapshot snapshot)
        {
            modifiedEntity.GetNavigationValue(referenceEntry.Metadata).Match(
                () => { },
                modifiedReference =>
                {
                    if (referenceEntry.TargetEntry is { State: not EntityState.Detached } existing
                        && ReferenceEquals(existing.Entity, modifiedReference)
                        && !snapshot.DetachedWithRoot)
                    {
                        return;
                    }

                    var key = referenceEntry.Metadata.TargetEntityType.FindPrimaryKey()
                              ?? throw new InvalidOperationException("Unable to determine entity key for reference target.");
                    var sameTarget = snapshot.Target.Bind(original => original.TryGetStableKey(key))
                        .Match(() => false, originalKey => modifiedReference.TryGetStableKey(key)
                            .Match(() => false, modifiedKey => originalKey.Equals(modifiedKey)));
                    if (sameTarget && !snapshot.DetachedWithRoot
                        && referenceEntry.TargetEntry is { State: not EntityState.Detached, Entity: { } })
                    {
                        var updateMethod = GetUpdateImmutableMethod(referenceEntry.Metadata.TargetEntityType.ClrType);
                        updateMethod.Invoke(null, [dbContext, modifiedReference]);
                        return;
                    }

                    var original = referenceEntry.TargetEntry;
                    referenceEntry.CurrentValue = modifiedReference;
                    modifiedReference.TryGetStableKey(key).Match(
                        () => dbContext.Entry(modifiedReference).State = EntityState.Added,
                        modifiedKey =>
                        {
                            var sameDetachedTarget = sameTarget && (snapshot.DetachedWithRoot || original is { State: EntityState.Detached, Entity: { } }
                                && original.Entity.TryGetStableKey(key).Match(
                                    () => false,
                                    originalKey => originalKey.Equals(modifiedKey)));
                            dbContext.Entry(modifiedReference).State = sameDetachedTarget
                                ? EntityState.Modified
                                : EntityState.Unchanged;
                        });
                });
        }
    }

    private static Dictionary<INavigationBase, CollectionSnapshot> CaptureCollections(EntityEntry entry, object modified) =>
        entry.Collections.ToDictionary(
            collection => collection.Metadata,
            collection => CaptureCollection(collection, modified));

    private static CollectionSnapshot CaptureCollection(CollectionEntry collection, object modified) =>
        new((collection.CurrentValue as IList).ToOption().Map(items => items.Cast<object>().ToArray()),
            modified.GetCollectionValue(collection.Metadata).Map(items => items.Cast<object>().ToArray()));

    private static Dictionary<INavigationBase, ReferenceSnapshot> CaptureReferences(EntityEntry entry) =>
        entry.References.ToDictionary(reference => reference.Metadata, CaptureReference);

    private static ReferenceSnapshot CaptureReference(ReferenceEntry reference) =>
        new(reference.TargetEntry?.Entity.ToOption() ?? None, reference.TargetEntry is { State: EntityState.Detached });

    private static Option<Option<object>> CaptureOriginalValue(PropertyEntry property)
    {
#pragma warning disable EF1001
        return property.Metadata.GetOriginalValueIndex() >= 0
            ? Some(property.OriginalValue.ToOption())
            : None;
#pragma warning restore EF1001
    }

    private sealed record ReferenceSnapshot(Option<object> Target, bool DetachedWithRoot);

    private sealed record CollectionSnapshot(Option<object[]> Original, Option<object[]> Modified);

    private sealed record TrackedReferenceSnapshot(INavigationBase Metadata, Option<object> Value);

    private sealed record TrackedEntrySnapshot(
        EntityEntry Entry, EntityState State, TrackedReferenceSnapshot[] References, TrackedPropertySnapshot[] Properties);

    private sealed record TrackedPropertySnapshot(
        string Name, Option<object> CurrentValue, Option<Option<object>> OriginalValue, bool IsModified, bool IsTemporary);

    private static MethodInfo GetUpdateImmutableMethod(Type entityType)
    {
        var method = typeof(ImmutableUpdateExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .SingleOrDefault(candidate =>
                candidate.Name == nameof(UpdateImmutable)
                && candidate.IsGenericMethodDefinition
                && candidate.GetGenericArguments().Length == 1
                && candidate.GetParameters().Length == 2
                && candidate.GetParameters()[0].ParameterType == typeof(DbContext)
                && candidate.GetParameters()[1].ParameterType == candidate.GetGenericArguments()[0]);

        return method?.MakeGenericMethod(entityType)
            ?? throw new InvalidOperationException("Unable to get UpdateImmutable method.");
    }

    private static MethodInfo GetUpdateImmutableCoreMethod(Type entityType) =>
        typeof(ImmutableUpdateExtensions)
            .GetMethod("UpdateImmutableCore", BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(entityType);

    extension(object entity)
    {
        private Option<CompositeKey> TryGetStableKey(IKey key)
        {
            var keyProperties = key.Properties;
            var values = new object[keyProperties.Count];

            for (int i = 0; i < keyProperties.Count; i++)
            {
                var prop = keyProperties[i];
                if (prop.IsShadowProperty())
                {
                    throw new InvalidOperationException($"Cannot get key value for shadow property {prop.Name}.");
                }

                var propertyInfo = prop.PropertyInfo
                                   ?? entity.GetType().GetProperty(prop.Name,
                                       BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                   ?? throw new InvalidOperationException(
                                       $"Key property '{prop.Name}' not found on type '{entity.GetType().Name}'.");

                var value = propertyInfo.GetValue(entity);

                var defaultValue = prop.ClrType.IsValueType ? Activator.CreateInstance(prop.ClrType) : null;
                if (Equals(value, defaultValue))
                {
                    return None;
                }

                values[i] = value!;
            }

            return Some(new CompositeKey(key, values.ToArray()));
        }
    }

    private record CompositeKey(IKey EntityKey, object[] Values)
    {
        public virtual bool Equals(CompositeKey? other) =>
            other is not null && Values.SequenceEqual(other.Values);

        public override int GetHashCode()
        {
            var hc = new HashCode();
            foreach (var v in Values)
            {
                hc.Add(v);
            }
            return hc.ToHashCode();
        }
    }

    extension(object source)
    {
        private Option<IEnumerable> GetCollectionValue(INavigationBase navigation) =>
            source.GetNavigationValue(navigation).Bind(value => (value as IEnumerable).ToOption());

        private Option<object> GetNavigationValue(INavigationBase navigation) =>
            navigation.PropertyInfo is { } propertyInfo ? propertyInfo.GetValue(source).ToOption()
            : navigation.FieldInfo is { } fieldInfo ? fieldInfo.GetValue(source).ToOption()
            : None;
    }
}