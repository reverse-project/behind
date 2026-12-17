using Behind.Common.Database;
using Behind.Common.Database.Implementation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.ChangeTracking.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using NSubstitute;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Behind.Tests.CommonDatabase;

public sealed class ImmutableUpdateExtensionsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task UpdateImmutable_UpdatesCollectionAndReferenceAgainstPostgreSql(bool byKey)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "immutable-update")
            .Build();
        await postgres.StartAsync();
        await using var context = new TestContext(
            new DbContextOptionsBuilder<TestContext>()
                .UseNpgsql(postgres.GetConnectionString())
                .Options);
        await context.Database.EnsureCreatedAsync();

        var reference = new ReferenceEntity { Value = "before-reference" };
        var root = new CollectionRootEntity
        {
            Name = "before",
            Children =
            [
                new ChildEntity { RootId = 0, LocalId = 1, Value = "keep" },
                new ChildEntity { RootId = 0, LocalId = 2, Value = "remove" }
            ],
            Reference = reference
        };
        context.Add(root);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var tracked = await context.CollectionRoots
            .Include(item => item.Children)
            .Include(item => item.Reference)
            .SingleAsync();
        var referenceId = tracked.Reference!.Id;
        var replacement = new CollectionRootEntity
        {
            Id = tracked.Id,
            Name = "after",
            ReferenceId = referenceId,
            Reference = new ReferenceEntity { Id = referenceId, Value = "after-reference" },
            Children =
            [
                new ChildEntity { RootId = tracked.Id, LocalId = 1, Value = "updated" },
                new ChildEntity { RootId = tracked.Id, LocalId = 3, Value = "added" }
            ]
        };

        if (byKey)
        {
            context.UpdateImmutable([tracked.Id], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.CollectionRoots
            .Include(item => item.Children)
            .Include(item => item.Reference)
            .SingleAsync();
        Assert.Equal("after", stored.Name);
        Assert.Equal("after-reference", stored.Reference?.Value);
        Assert.Equal(
            ["updated", "added"],
            stored.Children.OrderBy(child => child.LocalId).Select(child => child.Value).ToArray());

        var other = new ReferenceEntity { Value = "other" };
        context.Add(other);
        await context.SaveChangesAsync();
        var otherId = other.Id;
        var rootId = stored.Id;
        var foreignKeyReplacement = new CollectionRootEntity
        {
            Id = rootId,
            Name = stored.Name,
            ReferenceId = otherId,
            Children = stored.Children
        };
        if (byKey)
        {
            context.UpdateImmutable([rootId], foreignKeyReplacement);
        }
        else
        {
            context.UpdateImmutable(foreignKeyReplacement);
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var switched = await context.CollectionRoots.Include(item => item.Reference).SingleAsync();
        Assert.Equal(otherId, switched.ReferenceId);
        Assert.Equal("other", switched.Reference?.Value);

        var empty = new RootEntity { Name = "empty" };
        context.Add(empty);
        await context.SaveChangesAsync();
        var emptyId = empty.Id;
        var assigned = new RootEntity
        {
            Id = emptyId,
            Name = "assigned",
            ReferenceId = otherId,
            Reference = new ReferenceEntity { Id = otherId, Value = "ignored" }
        };
        if (byKey)
        {
            context.UpdateImmutable([emptyId], assigned);
        }
        else
        {
            context.UpdateImmutable(assigned);
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var assignedRoot = await context.Roots.Include(item => item.Reference).SingleAsync();
        Assert.Equal(otherId, assignedRoot.ReferenceId);
        Assert.Equal("other", assignedRoot.Reference?.Value);
    }

    [Fact]
    public void UpdateImmutable_RejectsUnregisteredEntityWithoutExplicitKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new UnregisteredEntity()));

        Assert.Equal("Unable to determine primary key for entity.", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_RejectsKeylessEntityWithoutExplicitKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new KeylessEntity { Value = 1 }));

        Assert.Equal("Unable to determine primary key for entity.", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_RejectsStableKeyWhenOriginalIsNotTracked()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new RootEntity { Id = 17 }));

        Assert.Equal("Original entity must be tracked.", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_RejectsCollectionWithoutPrimaryKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new CollectionRootEntity();
        var entry = context.Entry(original);
        var realNavigation = entry.Collection(entity => entity.Children).Metadata;
        var navigation = Substitute.For<INavigationBase>();
        var target = Substitute.For<IEntityType>();
        target.FindPrimaryKey().Returns((IKey?)null);
        navigation.PropertyInfo.Returns(realNavigation.PropertyInfo);
        navigation.TargetEntityType.Returns(target);
#pragma warning disable EF1001
        var internalEntry = ((IInfrastructure<InternalEntityEntry>)entry).Instance;
        var collection = new KeylessCollectionEntry(internalEntry, realNavigation) { TestMetadata = navigation };
#pragma warning restore EF1001

        var exception = Assert.Throws<TargetInvocationException>(() =>
            InvokeNavigationUpdate("UpdateCollection", context, collection, new CollectionRootEntity()));

        Assert.Equal("Unable to determine key properties for collection items.", exception.InnerException?.Message);
    }

    [Fact]
    public void UpdateImmutable_RejectsDuplicateStableKeysInOriginalCollection()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new CollectionRootEntity
        {
            Children =
            [
                new ChildEntity { RootId = 1, LocalId = 2 },
                new ChildEntity { RootId = 1, LocalId = 2 }
            ]
        };
        var collection = context.Entry(original).Collection(entity => entity.Children);

        var exception = Assert.Throws<TargetInvocationException>(() =>
            InvokeNavigationUpdate("UpdateCollection", context, collection, new CollectionRootEntity()));

        Assert.IsType<ArgumentException>(exception.InnerException);
    }

    [Fact]
    public void UpdateImmutable_RejectsReferenceWithoutPrimaryKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var entry = context.Entry(new RootEntity());
        var realNavigation = entry.Reference(entity => entity.Reference).Metadata;
        var navigation = Substitute.For<INavigationBase>();
        var target = Substitute.For<IEntityType>();
        target.FindPrimaryKey().Returns((IKey?)null);
        navigation.PropertyInfo.Returns(realNavigation.PropertyInfo);
        navigation.TargetEntityType.Returns(target);
#pragma warning disable EF1001
        var internalEntry = ((IInfrastructure<InternalEntityEntry>)entry).Instance;
        var reference = new KeylessReferenceEntry(internalEntry, realNavigation) { TestMetadata = navigation };
#pragma warning restore EF1001
        var replacement = new RootEntity { Reference = new ReferenceEntity() };

        var exception = Assert.Throws<TargetInvocationException>(() =>
            InvokeNavigationUpdate("UpdateReference", context, reference, replacement));

        Assert.Equal("Unable to determine entity key for reference target.", exception.InnerException?.Message);
    }

    private static void InvokeNavigationUpdate(string method, DbContext context, object entry, object modified) =>
        typeof(ImmutableUpdateExtensions).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [context, entry, modified]);

#pragma warning disable EF1001
    private sealed class KeylessCollectionEntry(InternalEntityEntry entry, INavigationBase navigation)
        : CollectionEntry(entry, navigation)
    {
        public INavigationBase? TestMetadata { get; init; }
        public override INavigationBase Metadata => TestMetadata ?? base.Metadata;
    }

    private sealed class KeylessReferenceEntry(InternalEntityEntry entry, INavigationBase navigation)
        : ReferenceEntry(entry, navigation)
    {
        public INavigationBase? TestMetadata { get; init; }
        public override INavigationBase Metadata => TestMetadata ?? base.Metadata;
        public override object? CurrentValue { get => null; set { } }
    }
#pragma warning restore EF1001

    [Fact]
    public void UpdateImmutable_ByKeyRejectsKeyCountMismatch()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable<RootEntity>([1, 2], new RootEntity { Id = 1 }));

        Assert.Contains("Expected 1 key values but received 2", exception.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void UpdateImmutable_ByKeyRejectsWrongCompositeKeyCountWithoutTrackingReplacement(int count)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var replacement = new CompositeEntity { TenantId = 1, Code = "a" };
        object[] keys = [1, "a", "extra"];

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(keys[..count], replacement));

        Assert.Equal($"Expected 2 key values but received {count}.", exception.Message);
        Assert.Equal(EntityState.Detached, context.Entry(replacement).State);
    }

    [Fact]
    public void UpdateImmutable_ByKeyRejectsUnregisteredEntityType()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable<UnregisteredEntity>([1], new UnregisteredEntity()));

        Assert.Contains("not found", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_ByKeyRejectsMissingOriginal()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable([17], new RootEntity { Id = 17 }));

        Assert.Equal("Original entity must exist.", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_RejectsUntrackedEntityWithoutStableKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new RootEntity()));

        Assert.Equal("Entity must have a valid stable key.", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_RejectsCompositeKeyWithNullComponent()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new CompositeEntity { TenantId = 1, Code = null! }));

        Assert.Equal("Entity must have a valid stable key.", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_RejectsCompositeKeyWithDefaultFirstComponent()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new CompositeEntity { Code = "valid" }));

        Assert.Equal("Entity must have a valid stable key.", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_RejectsNullStringPrimaryKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var replacement = new StringKeyEntity { Id = null! };

        var exception = Assert.Throws<InvalidOperationException>(() => context.UpdateImmutable(replacement));

        Assert.Equal("Entity must have a valid stable key.", exception.Message);
        Assert.Equal(EntityState.Detached, context.Entry(replacement).State);
    }

    [Fact]
    public async Task UpdateImmutable_AcceptsEmptyStringPrimaryKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.Add(new StringKeyEntity { Id = "", Name = "before" });
        await context.SaveChangesAsync();

        context.UpdateImmutable(new StringKeyEntity { Id = "", Name = "after" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        Assert.Equal("after", (await context.Set<StringKeyEntity>().SingleAsync()).Name);
    }

    [Fact]
    public void UpdateImmutable_RejectsFieldOnlyKeyWithoutMatchingProperty()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new FieldKeyEntity(7)));

        Assert.Equal("Key property '_id' not found on type 'FieldKeyEntity'.", exception.Message);
    }

    [Fact]
    public void UpdateImmutable_IgnoresReferenceWithoutPropertyOrFieldMetadata()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var entry = context.Entry(new RootEntity());
        var realNavigation = entry.Reference(entity => entity.Reference).Metadata;
        var navigation = Substitute.For<INavigationBase>();
#pragma warning disable EF1001
        var internalEntry = ((IInfrastructure<InternalEntityEntry>)entry).Instance;
        var reference = new KeylessReferenceEntry(internalEntry, realNavigation) { TestMetadata = navigation };
#pragma warning restore EF1001
        var replacement = new RootEntity { Reference = new ReferenceEntity { Value = "new" } };

        InvokeNavigationUpdate("UpdateReference", context, reference, replacement);

        Assert.Equal(EntityState.Detached, context.Entry(replacement.Reference).State);
    }

    [Fact]
    public void UpdateImmutable_IgnoresCollectionWithoutPropertyOrFieldMetadata()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new CollectionRootEntity { Children = [new ChildEntity { RootId = 1, LocalId = 1 }] };
        var entry = context.Entry(original);
        var realNavigation = entry.Collection(entity => entity.Children).Metadata;
        var navigation = Substitute.For<INavigationBase>();
#pragma warning disable EF1001
        var internalEntry = ((IInfrastructure<InternalEntityEntry>)entry).Instance;
        var collection = new KeylessCollectionEntry(internalEntry, realNavigation) { TestMetadata = navigation };
#pragma warning restore EF1001
        var child = new ChildEntity { RootId = 1, LocalId = 2 };

        InvokeNavigationUpdate("UpdateCollection", context, collection,
            new CollectionRootEntity { Children = [child] });

        Assert.Equal(EntityState.Detached, context.Entry(child).State);
        Assert.Equal(EntityState.Detached, context.Entry(original.Children[0]).State);
    }

    [Fact]
    public void UpdateImmutable_RejectsShadowPrimaryKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new ShadowKeyEntity()));

        Assert.Contains("Cannot get key value for shadow property", exception.Message);
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyPersistsTheReplacementValues()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.Roots.Add(new RootEntity { Id = 29, Name = "before" });
        await context.SaveChangesAsync();

        context.UpdateImmutable<RootEntity>([29], new RootEntity { Id = 29, Name = "after" });
        await context.SaveChangesAsync();

        var stored = await context.Roots.AsNoTracking().SingleAsync(root => root.Id == 29);
        Assert.Equal("after", stored.Name);
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyAssignsKeyToReplacementWithDefaultKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.Roots.Add(new RootEntity { Id = 29, Name = "before" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var replacement = new RootEntity { Name = "after" };

        context.UpdateImmutable([29], replacement);

        Assert.Equal(29, replacement.Id);
        Assert.Equal(EntityState.Modified, context.Entry(replacement).State);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var stored = await context.Roots.SingleAsync();
        Assert.Equal(29, stored.Id);
        Assert.Equal("after", stored.Name);
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyRejectsConflictingNonDefaultReplacementKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.Roots.AddRange(
            new RootEntity { Id = 29, Name = "before" },
            new RootEntity { Id = 30, Name = "other" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var replacement = new RootEntity { Id = 30, Name = "after" };

        var exception = Assert.Throws<InvalidOperationException>(() => context.UpdateImmutable([29], replacement));
        Assert.Contains("part of a key", exception.Message);
        context.ChangeTracker.Clear();

        Assert.Equal(["before", "other"], await context.Roots.OrderBy(root => root.Id)
            .Select(root => root.Name).ToArrayAsync());
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyPreservesShadowValues()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new RootEntity { Id = 29, Name = "before" };
        context.Add(original);
        context.Entry(original).Property("ShadowValue").CurrentValue = "preserved";
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var replacement = new RootEntity { Id = 29, Name = "after" };

        context.UpdateImmutable([29], replacement);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.SingleAsync();
        Assert.Equal(29, stored.Id);
        Assert.Equal("after", stored.Name);
        Assert.Equal("preserved", context.Entry(stored).Property("ShadowValue").CurrentValue);
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyUpdatesEntityWithShadowPrimaryKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new ShadowKeyEntity { Value = "before" };
        context.Add(original);
        await context.SaveChangesAsync();
        var id = context.Entry(original).Property<int>("ShadowId").CurrentValue;
        context.ChangeTracker.Clear();
        var replacement = new ShadowKeyEntity { Value = "after" };

        context.UpdateImmutable([id], replacement);

        Assert.Equal(id, context.Entry(replacement).Property<int>("ShadowId").CurrentValue);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        Assert.Equal("after", (await context.Set<ShadowKeyEntity>().SingleAsync()).Value);
    }

    [Fact]
    public async Task UpdateImmutable_UsesAllCompositeKeyComponents()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.CompositeEntities.AddRange(
            new CompositeEntity { TenantId = 1, Code = "a", Name = "before" },
            new CompositeEntity { TenantId = 2, Code = "a", Name = "other" });
        await context.SaveChangesAsync();

        context.UpdateImmutable(new CompositeEntity { TenantId = 1, Code = "a", Name = "after" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        Assert.Equal(["after", "other"], await context.CompositeEntities.OrderBy(e => e.TenantId)
            .Select(e => e.Name).ToArrayAsync());
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyUsesAllCompositeKeyComponents()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.CompositeEntities.AddRange(
            new CompositeEntity { TenantId = 1, Code = "a", Name = "before" },
            new CompositeEntity { TenantId = 1, Code = "b", Name = "other" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        context.UpdateImmutable([1, "a"], new CompositeEntity { TenantId = 1, Code = "a", Name = "after" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        Assert.Equal(["after", "other"], await context.CompositeEntities.OrderBy(e => e.Code)
            .Select(e => e.Name).ToArrayAsync());
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyRejectsNullCompositeKeyOnReplacement()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.CompositeEntities.Add(new CompositeEntity { TenantId = 3, Code = "x", Name = "before" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var replacement = new CompositeEntity { Code = null!, Name = "after" };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable([3, "x"], replacement));
        Assert.Contains("primary key property 'Code' is null", exception.Message);
        context.ChangeTracker.Clear();
        Assert.Equal("before", (await context.CompositeEntities.SingleAsync()).Name);
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyDoesNotMatchPartialCompositeKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.CompositeEntities.Add(new CompositeEntity { TenantId = 3, Code = "x", Name = "before" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var replacement = new CompositeEntity { TenantId = 3, Code = "missing", Name = "after" };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable([3, "missing"], replacement));

        Assert.Equal("Original entity must exist.", exception.Message);
        Assert.Equal(EntityState.Detached, context.Entry(replacement).State);
        Assert.Equal("before", (await context.CompositeEntities.SingleAsync()).Name);
    }

    [Fact]
    public async Task UpdateImmutable_UsesTheTrackedOriginalAndReplacesScalarValues()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.Roots.Add(new RootEntity { Id = 31, Name = "before" });
        await context.SaveChangesAsync();
        var tracked = await context.Roots.SingleAsync(root => root.Id == 31);

        context.UpdateImmutable(new RootEntity { Id = tracked.Id, Name = "after" });
        await context.SaveChangesAsync();

        Assert.Equal("after", await context.Roots.AsNoTracking()
            .Where(root => root.Id == 31).Select(root => root.Name).SingleAsync());
    }

    [Fact]
    public async Task UpdateImmutable_UpdatesTrackedCollectionAndParent()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new CollectionRootEntity
        {
            Name = "before",
            Children =
            [
                new ChildEntity { LocalId = 1, Value = "keep" },
                new ChildEntity { LocalId = 2, Value = "remove" }
            ]
        };
        context.Add(original);
        await context.SaveChangesAsync();

        var tracked = await context.CollectionRoots.Include(root => root.Children)
            .SingleAsync(root => root.Id == original.Id);
        var replacement = new CollectionRootEntity
        {
            Id = tracked.Id,
            Name = "after",
            Children =
            [
                new ChildEntity { RootId = tracked.Id, LocalId = 1, Value = "updated" },
                new ChildEntity { RootId = tracked.Id, LocalId = 3, Value = "added" }
            ]
        };

        context.UpdateImmutable(replacement);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.CollectionRoots.Include(root => root.Children)
            .SingleAsync(root => root.Id == tracked.Id);
        Assert.Equal("after", stored.Name);
        Assert.Equal(
            ["updated", "added"],
            stored.Children.OrderBy(child => child.LocalId).Select(child => child.Value).ToArray());
        Assert.Equal([1, 3],
            stored.Children.OrderBy(child => child.LocalId).Select(child => child.LocalId).ToArray());
    }

    [Fact]
    public async Task UpdateImmutable_DoesNothingWhenOriginalCollectionIsNull()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new CollectionRootEntity { Name = "before" };
        context.Add(original);
        await context.SaveChangesAsync();

        var tracked = await context.CollectionRoots.Include(root => root.Children)
            .SingleAsync(root => root.Id == original.Id);
        context.Entry(tracked).Collection(root => root.Children).CurrentValue = null;
        var replacement = new CollectionRootEntity
        {
            Id = tracked.Id,
            Name = "after",
            Children = [new ChildEntity { RootId = tracked.Id, LocalId = 1, Value = "added" }]
        };

        context.UpdateImmutable(replacement);

        Assert.Equal(EntityState.Modified, context.Entry(replacement).State);
        var childEntry = Assert.Single(context.ChangeTracker.Entries<ChildEntity>());
        Assert.Equal(EntityState.Unchanged, childEntry.State);
    }

    [Fact]
    public async Task UpdateImmutable_DoesNothingWhenModifiedCollectionIsNull()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new CollectionRootEntity
        {
            Name = "before",
            Children = [new ChildEntity { LocalId = 1, Value = "keep" }]
        };
        context.Add(original);
        await context.SaveChangesAsync();

        var tracked = await context.CollectionRoots.Include(root => root.Children)
            .SingleAsync(root => root.Id == original.Id);
        Assert.NotNull(context.Entry(tracked).Collection(root => root.Children).Metadata.PropertyInfo);
        var replacement = new CollectionRootEntity { Id = tracked.Id, Name = "after", Children = null! };

        context.UpdateImmutable(replacement);
        await context.SaveChangesAsync();

        Assert.Equal("keep", await context.Children.Select(child => child.Value).SingleAsync());
    }

    [Fact]
    public async Task UpdateImmutable_RejectsCollectionWithShadowPrimaryKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new ShadowCollectionRootEntity { Name = "before" };
        context.Add(original);
        await context.SaveChangesAsync();

        var tracked = await context.ShadowCollectionRoots
            .Include(root => root.Children)
            .SingleAsync(root => root.Id == original.Id);
        var replacement = new ShadowCollectionRootEntity
        {
            Id = tracked.Id,
            Name = "after",
            Children = [new ShadowChildEntity { RootId = tracked.Id, Value = "added" }]
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(replacement));

        Assert.Equal("Cannot update collections with shadow key properties.", exception.Message);
    }

    [Fact]
    public async Task UpdateImmutable_UpdatesTrackedReferenceAndParent()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new RootEntity
        {
            Name = "before",
            Reference = new ReferenceEntity { Value = "before" }
        };
        context.Add(original);
        await context.SaveChangesAsync();

        var tracked = await context.Roots.Include(root => root.Reference)
            .SingleAsync(root => root.Id == original.Id);
        var updatedReference = tracked.Reference!;
        updatedReference.Value = "replacement";
        context.UpdateImmutable(new RootEntity
        {
            Id = tracked.Id,
            Name = "updated",
            ReferenceId = updatedReference.Id,
            Reference = updatedReference
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.Include(root => root.Reference)
            .SingleAsync(root => root.Id == tracked.Id);
        Assert.Equal("updated", stored.Name);
        Assert.Equal("replacement", stored.Reference?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_UpdatesDistinctReferenceWithTrackedKey(bool byKey)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var root = new RootEntity { Name = "before", Reference = new ReferenceEntity { Value = "before" } };
        context.Add(root);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var referenceId = root.Reference!.Id;
        context.ChangeTracker.Clear();
        await context.Roots.Include(entity => entity.Reference).SingleAsync();

        var replacement = new RootEntity
        {
            Id = rootId,
            Name = "after",
            ReferenceId = referenceId,
            Reference = new ReferenceEntity { Id = referenceId, Value = "after" }
        };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Equal(referenceId, stored.ReferenceId);
        Assert.Equal("after", stored.Reference?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_PreservesOtherTrackedOwnersOfUpdatedReference(bool byKey)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var reference = new ReferenceEntity { Value = "before" };
        var root = new RootEntity { Name = "first", Reference = reference };
        var other = new RootEntity { Name = "second", Reference = reference };
        context.AddRange(root, other);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var otherId = other.Id;
        var referenceId = reference.Id;
        context.ChangeTracker.Clear();
        var tracked = await context.Roots.Include(entity => entity.Reference).ToListAsync();
        tracked.Single(entity => entity.Id == otherId).Name = "pending";

        var replacement = new RootEntity
        {
            Id = rootId,
            Name = "updated",
            ReferenceId = referenceId,
            Reference = new ReferenceEntity { Id = referenceId, Value = "after" }
        };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.Include(entity => entity.Reference).OrderBy(entity => entity.Id).ToListAsync();
        Assert.Equal("updated", stored.Single(entity => entity.Id == rootId).Name);
        var storedOther = stored.Single(entity => entity.Id == otherId);
        Assert.Equal("pending", storedOther.Name);
        Assert.Equal(referenceId, storedOther.ReferenceId);
        Assert.Equal("after", storedOther.Reference?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_PreservesRequiredOwnersOfUpdatedReference(bool byKey)
    {
        using var database = new TestDatabase();
        await using var context = database.CreateContext();
        await AssertRequiredOwnersAsync(context, byKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task UpdateImmutable_PreservesRequiredReferencesAgainstPostgreSql(bool byKey)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "immutable-update")
            .Build();
        await postgres.StartAsync();
        await using var context = new TestContext(new DbContextOptionsBuilder<TestContext>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options);
        await context.Database.EnsureCreatedAsync();
        await AssertRequiredOwnersAsync(context, byKey);
        context.ChangeTracker.Clear();
        await AssertRequiredOneToOneAsync(context, byKey);
    }

    private static async Task AssertRequiredOwnersAsync(TestContext context, bool byKey)
    {
        var reference = new ReferenceEntity
        {
            Value = "before",
            Children =
            [
                new ReferenceChild { Value = "child-before" },
                new ReferenceChild { Value = "child-to-remove" }
            ]
        };
        var root = new RequiredOwner { Name = "first", Reference = reference };
        var other = new RequiredOwner { Name = "second", Reference = reference };
        var removed = new RequiredOwner { Name = "removed", Reference = reference };
        context.AddRange(root, other, removed);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var otherId = other.Id;
        var removedId = removed.Id;
        var referenceId = reference.Id;
        var childId = reference.Children.Single(child => child.Value == "child-before").Id;
        var childToRemoveId = reference.Children.Single(child => child.Value == "child-to-remove").Id;
        context.ChangeTracker.Clear();
        var tracked = await context.Set<RequiredOwner>()
            .Include(item => item.Reference).ThenInclude(item => item.Children).ToListAsync();
        var pending = tracked.Single(item => item.Id == otherId);
        pending.Name = "pending";
        var trackedReference = pending.Reference;
        var childToRemove = trackedReference.Children.Single(child => child.Id == childToRemoveId);
        var deleted = tracked.Single(item => item.Id == removedId);
        context.Remove(deleted);
        var removedChild = new ReferenceChild { Value = "removed", Reference = pending.Reference };
        context.Add(removedChild);
        var added = new RequiredOwner { Name = "added", Reference = pending.Reference };
        context.Add(added);
        var replacementReference = new ReferenceEntity
        {
            Id = referenceId,
            Value = "after",
            Children = [new ReferenceChild { Id = childId, ReferenceId = referenceId, Value = "child-after" }]
        };
        var replacement = new RequiredOwner
        {
            Id = rootId,
            Name = "updated",
            ReferenceId = referenceId,
            Reference = replacementReference
        };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }
        Assert.NotEqual(EntityState.Detached, context.Entry(pending).State);
        Assert.Equal(EntityState.Added, context.Entry(added).State);
        Assert.Equal(EntityState.Deleted, context.Entry(deleted).State);
        Assert.True(context.Entry(pending).Property(item => item.Name).IsModified);
        Assert.False(context.Entry(pending).Property(item => item.ReferenceId).IsModified);
        Assert.Same(replacementReference, replacement.Reference);
        Assert.Same(replacementReference, pending.Reference);
        Assert.Equal(EntityState.Deleted, context.Entry(childToRemove).State);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var stored = await context.Set<RequiredOwner>().Include(item => item.Reference).ToListAsync();
        Assert.Equal("updated", stored.Single(item => item.Id == rootId).Name);
        var storedOther = stored.Single(item => item.Id == otherId);
        Assert.Equal("pending", storedOther.Name);
        Assert.Equal(referenceId, storedOther.ReferenceId);
        Assert.Equal("after", storedOther.Reference.Value);
        Assert.Equal(referenceId, stored.Single(item => item.Name == "added").ReferenceId);
        Assert.DoesNotContain(stored, item => item.Id == removedId);
        var storedChildren = await context.Set<ReferenceChild>().ToListAsync();
        var storedChild = Assert.Single(storedChildren);
        Assert.Equal(childId, storedChild.Id);
        Assert.Equal("child-after", storedChild.Value);
        Assert.DoesNotContain(storedChildren, child => child.Id == childToRemoveId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_UpdatesRequiredOneToOneReference(bool byKey)
    {
        using var database = new TestDatabase();
        await using var context = database.CreateContext();
        await AssertRequiredOneToOneAsync(context, byKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_PreservesPendingValueOnSameOneToOneDetail(bool byKey)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var root = new OneToOneRoot { Name = "before", Detail = new OneToOneDetail { Value = "before" } };
        context.Add(root);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var tracked = await context.Set<OneToOneRoot>().Include(item => item.Detail).SingleAsync();
        var detail = tracked.Detail;
        detail.Value = "pending";
        var replacement = new OneToOneRoot { Id = tracked.Id, Name = "after", Detail = detail };
        if (byKey)
        {
            context.UpdateImmutable([tracked.Id], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }

        Assert.Same(detail, replacement.Detail);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Set<OneToOneRoot>().Include(item => item.Detail).SingleAsync();
        Assert.Equal("after", stored.Name);
        Assert.Equal("pending", stored.Detail.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_PreservesNotifyingOwnerSnapshotAndNullValues(bool byKey)
    {
        using var database = new TestDatabase();
        await using var context = database.CreateContext();

        await AssertNotifyingOwnerSnapshotAsync(context, byKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task UpdateImmutable_PreservesNotifyingOwnerSnapshotAndNullValuesAgainstPostgreSql(bool byKey)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "immutable-update")
            .Build();
        await postgres.StartAsync();
        await using var context = new TestContext(new DbContextOptionsBuilder<TestContext>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options);
        await context.Database.EnsureCreatedAsync();

        await AssertNotifyingOwnerSnapshotAsync(context, byKey);
    }

    private static async Task AssertNotifyingOwnerSnapshotAsync(TestContext context, bool byKey)
    {
        var reference = new ReferenceEntity { Value = "before" };
        var root = new NotifyingOwner
        {
            Name = "first",
            NullableValue = "present",
            Reference = reference
        };
        var other = new NotifyingOwner
        {
            Name = "second",
            NullableValue = "also present",
            Reference = reference
        };
        context.AddRange(root, other);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var otherId = other.Id;
        var referenceId = reference.Id;
        context.ChangeTracker.Clear();

        var owners = await context.Set<NotifyingOwner>().Include(owner => owner.Reference).ToListAsync();
        var pending = owners.Single(owner => owner.Id == otherId);
        pending.Name = "pending";
        pending.NullableValue = null;
        var replacementReference = new ReferenceEntity { Id = referenceId, Value = "after" };
        var replacement = new NotifyingOwner
        {
            Id = rootId,
            Name = "updated",
            ReferenceId = referenceId,
            Reference = replacementReference
        };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }

        Assert.NotEqual(EntityState.Detached, context.Entry(pending).State);
        Assert.Equal("pending", pending.Name);
        Assert.Null(pending.NullableValue);
        Assert.True(context.Entry(pending).Property(owner => owner.Name).IsModified);
        Assert.True(context.Entry(pending).Property(owner => owner.NullableValue).IsModified);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var storedOwners = await context.Set<NotifyingOwner>().Include(owner => owner.Reference).ToListAsync();
        var storedPending = storedOwners.Single(owner => owner.Id == otherId);
        Assert.Equal("pending", storedPending.Name);
        Assert.Null(storedPending.NullableValue);
        Assert.Equal("updated", storedOwners.Single(owner => owner.Id == rootId).Name);
        Assert.Equal("after", storedPending.Reference?.Value);
    }

    private static async Task AssertRequiredOneToOneAsync(TestContext context, bool byKey)
    {
        var root = new OneToOneRoot { Name = "before", Detail = new OneToOneDetail { Value = "before" } };
        context.Add(root);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var detailId = root.Detail.Id;
        context.ChangeTracker.Clear();
        await context.Set<OneToOneRoot>().Include(item => item.Detail).SingleAsync();
        var detail = new OneToOneDetail { Id = detailId, RootId = rootId, Value = "after" };
        var replacement = new OneToOneRoot { Id = rootId, Name = "after", Detail = detail };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }
        Assert.Same(detail, replacement.Detail);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var stored = await context.Set<OneToOneRoot>().Include(item => item.Detail).SingleAsync();
        Assert.Equal("after", stored.Name);
        Assert.Equal(detailId, stored.Detail.Id);
        Assert.Equal("after", stored.Detail.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_AssignsDistinctInstanceOfAlreadyTrackedReference(bool byKey)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var root = new RootEntity { Name = "before" };
        var reference = new ReferenceEntity { Value = "existing" };
        context.AddRange(root, reference);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var referenceId = reference.Id;

        var replacement = new RootEntity
        {
            Id = rootId,
            Name = "after",
            ReferenceId = referenceId,
            Reference = new ReferenceEntity { Id = referenceId, Value = "ignored" }
        };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Equal(referenceId, stored.ReferenceId);
        Assert.Equal("existing", stored.Reference?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_ReplacesLoadedReferenceByForeignKey(bool byKey)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var root = new RootEntity { Name = "before", Reference = new ReferenceEntity { Value = "first" } };
        var other = new ReferenceEntity { Value = "second" };
        context.AddRange(root, other);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var otherId = other.Id;
        context.ChangeTracker.Clear();
        await context.Roots.Include(entity => entity.Reference).SingleAsync();

        var replacement = new RootEntity { Id = rootId, Name = "after", ReferenceId = otherId };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Equal(otherId, stored.ReferenceId);
        Assert.Equal("second", stored.Reference?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_SwitchesToDifferentExistingReferenceWithoutApplyingReplacementPayload(bool byKey)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var root = new RootEntity { Name = "before", Reference = new ReferenceEntity { Value = "first" } };
        var other = new ReferenceEntity { Value = "second" };
        context.AddRange(root, other);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var otherId = other.Id;
        context.ChangeTracker.Clear();
        await context.Roots.Include(entity => entity.Reference).SingleAsync();

        var replacement = new RootEntity
        {
            Id = rootId,
            Name = "after",
            ReferenceId = otherId,
            Reference = new ReferenceEntity { Id = otherId, Value = "replacement payload" }
        };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Equal(otherId, stored.ReferenceId);
        Assert.Equal("second", stored.Reference?.Value);
        Assert.Equal(2, await context.References.CountAsync());
    }

    [Fact]
    public async Task UpdateImmutable_RemovesReferenceWhenModifiedNavigationIsNull()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new RootEntity
        {
            Name = "before",
            Reference = new ReferenceEntity { Value = "before" }
        };
        context.Add(original);
        await context.SaveChangesAsync();

        var tracked = await context.Roots.Include(root => root.Reference)
            .SingleAsync(root => root.Id == original.Id);
        context.UpdateImmutable(new RootEntity { Id = tracked.Id, Name = tracked.Name });
        await context.SaveChangesAsync();

        var withoutReference = await context.Roots.AsNoTracking().Include(root => root.Reference)
            .SingleAsync(root => root.Id == tracked.Id);
        Assert.Null(withoutReference.ReferenceId);
        Assert.Null(withoutReference.Reference);
    }

    [Fact]
    public async Task UpdateImmutable_AddsReferenceToPreviouslyEmptyNavigation()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new RootEntity { Name = "before" };
        context.Add(original);
        await context.SaveChangesAsync();

        var tracked = await context.Roots.Include(root => root.Reference)
            .SingleAsync(root => root.Id == original.Id);
        context.UpdateImmutable(new RootEntity
        {
            Id = tracked.Id,
            Name = "after",
            Reference = new ReferenceEntity { Value = "added" }
        });
        await context.SaveChangesAsync();

        var result = await context.Roots.AsNoTracking().Include(root => root.Reference)
            .SingleAsync(root => root.Id == tracked.Id);
        Assert.Equal("added", result.Reference?.Value);
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyAddsReferenceToPreviouslyEmptyNavigation()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new RootEntity { Name = "before" };
        context.Add(original);
        await context.SaveChangesAsync();
        var id = original.Id;
        context.ChangeTracker.Clear();
        var reference = new ReferenceEntity { Value = "added" };

        context.UpdateImmutable([id], new RootEntity { Id = id, Name = "after", Reference = reference });

        Assert.Equal(EntityState.Added, context.Entry(reference).State);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var stored = await context.Roots.Include(root => root.Reference).SingleAsync();
        Assert.Equal("after", stored.Name);
        Assert.Equal("added", stored.Reference?.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateImmutable_PreservesUnloadedReferenceWhenForeignKeyIsRetained(bool byKey)
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var root = new RootEntity { Name = "before", Reference = new ReferenceEntity { Value = "target" } };
        context.Add(root);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var referenceId = root.Reference!.Id;
        context.ChangeTracker.Clear();
        if (!byKey)
        {
            await context.Roots.SingleAsync();
        }

        var replacement = new RootEntity { Id = rootId, Name = "after", ReferenceId = referenceId };
        if (byKey)
        {
            context.UpdateImmutable([rootId], replacement);
        }
        else
        {
            context.UpdateImmutable(replacement);
        }
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Equal("after", stored.Name);
        Assert.Equal(referenceId, stored.ReferenceId);
        Assert.Equal("target", stored.Reference?.Value);
        Assert.Single(await context.References.ToListAsync());
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyClearsNullReferenceNavigationWithoutDeletingTarget()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var root = new RootEntity
        {
            Name = "before",
            Reference = new ReferenceEntity { Value = "preserved" }
        };
        context.Add(root);
        await context.SaveChangesAsync();
        var id = root.Id;
        await context.Roots.Include(entity => entity.Reference).SingleAsync();

        context.UpdateImmutable([id], new RootEntity { Id = id, Name = "after" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Null(stored.ReferenceId);
        Assert.Null(stored.Reference);
        Assert.Equal("preserved", (await context.References.SingleAsync()).Value);
    }

    [Fact]
    public async Task UpdateImmutable_ExistingReferenceWithStableKeyIsNotInserted()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var reference = new ReferenceEntity { Value = "existing" };
        var root = new RootEntity { Name = "before" };
        context.AddRange(reference, root);
        await context.SaveChangesAsync();
        var referenceId = reference.Id;
        var rootId = root.Id;
        context.ChangeTracker.Clear();
        await context.Roots.SingleAsync();
        var replacementReference = new ReferenceEntity { Id = referenceId, Value = "ignored" };

        context.UpdateImmutable(new RootEntity
        {
            Id = rootId,
            Name = "after",
            Reference = replacementReference
        });

        Assert.Equal(EntityState.Unchanged, context.Entry(replacementReference).State);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var stored = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Equal(referenceId, stored.ReferenceId);
        Assert.Equal("existing", stored.Reference?.Value);
        Assert.Equal(1, await context.References.CountAsync());
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyAttachesExistingReferenceWithoutInsertingOrModifyingIt()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var reference = new ReferenceEntity { Value = "original" };
        var root = new RootEntity { Name = "before" };
        context.AddRange(reference, root);
        await context.SaveChangesAsync();
        var rootId = root.Id;
        var referenceId = reference.Id;
        context.ChangeTracker.Clear();
        var replacementReference = new ReferenceEntity { Id = referenceId, Value = "ignored" };

        context.UpdateImmutable([rootId], new RootEntity
        {
            Id = rootId, Name = "after", Reference = replacementReference
        });

        Assert.Equal(EntityState.Unchanged, context.Entry(replacementReference).State);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var stored = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Equal(referenceId, stored.ReferenceId);
        Assert.Equal("original", stored.Reference?.Value);
        Assert.Single(await context.References.ToListAsync());
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyRejectsEntityTypeWithoutPrimaryKey()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable<KeylessEntity>([1], new KeylessEntity { Value = 1 }));

        Assert.Contains("has no primary key", exception.Message);
    }

    [Fact]
    public async Task UpdateImmutable_ByKeyUpdatesPrimaryKeyAndName()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.Roots.Add(new RootEntity { Id = 41, Name = "before" });
        await context.SaveChangesAsync();

        context.UpdateImmutable([41], new RootEntity { Id = 41, Name = "after" });
        await context.SaveChangesAsync();

        Assert.Equal("after", (await context.Roots.SingleAsync(entity => entity.Id == 41)).Name);
    }

    [Fact]
    public void UpdateImmutable_ByKeyRejectsKeylessEntity()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable<KeylessEntity>([], new KeylessEntity()));

        Assert.Contains("has no primary key", exception.Message);
    }

    [Fact]
    public async Task UpdateImmutable_ReferenceWithNoTrackedTargetAddsReplacement()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.Roots.Add(new RootEntity { Name = "before" });
        await context.SaveChangesAsync();
        var root = await context.Roots.SingleAsync();

        context.UpdateImmutable(new RootEntity
        {
            Id = root.Id,
            Name = "after",
            Reference = new ReferenceEntity { Value = "replacement" }
        });
        await context.SaveChangesAsync();

        var result = await context.Roots.Include(entity => entity.Reference).SingleAsync();
        Assert.Equal("replacement", result.Reference?.Value);
    }

    [Fact]
    public async Task UpdateImmutable_ReadsCollectionNavigationFromField()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new FieldNavigationRootEntity { Name = "before" };
        context.Add(original);
        await context.SaveChangesAsync();

        var tracked = await context.FieldNavigationRoots.SingleAsync(root => root.Id == original.Id);
        var navigation = context.Entry(tracked).Collection("_children").Metadata;
        Assert.Null(navigation.PropertyInfo);
        Assert.NotNull(navigation.FieldInfo);
        var replacement = new FieldNavigationRootEntity { Id = tracked.Id, Name = "after" };
        replacement.SetChildren(new FieldNavigationChildEntity
        {
            RootId = tracked.Id,
            LocalId = 1,
            Value = "added"
        });

        context.UpdateImmutable(replacement);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.FieldNavigationRoots
            .Include("_children")
            .SingleAsync(root => root.Id == tracked.Id);
        Assert.Equal("after", stored.Name);
        Assert.Equal("added", Assert.Single(await context.FieldNavigationChildren.ToListAsync()).Value);
    }

    [Fact]
    public async Task UpdateImmutable_ReadsReferenceNavigationFromField()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new FieldReferenceRootEntity();
        context.Add(original);
        await context.SaveChangesAsync();
        var navigation = context.Entry(original).Reference("_reference").Metadata;
        Assert.Null(navigation.PropertyInfo);
        Assert.NotNull(navigation.FieldInfo);
        var reference = new ReferenceEntity { Value = "added through field" };
        var replacement = new FieldReferenceRootEntity { Id = original.Id };
        replacement.SetReference(reference);

        context.UpdateImmutable(replacement);
        Assert.Equal(EntityState.Added, context.Entry(reference).State);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Set<FieldReferenceRootEntity>().Include("_reference").SingleAsync();
        Assert.Equal("added through field", stored.GetReference()?.Value);
    }

    [Fact]
    public async Task UpdateImmutable_NullFieldReferenceClearsRelationship()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var original = new FieldReferenceRootEntity();
        original.SetReference(new ReferenceEntity { Value = "existing" });
        context.Add(original);
        await context.SaveChangesAsync();
        var id = original.Id;
        context.ChangeTracker.Clear();
        await context.Set<FieldReferenceRootEntity>().Include("_reference").SingleAsync();

        context.UpdateImmutable(new FieldReferenceRootEntity { Id = id });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Set<FieldReferenceRootEntity>().Include("_reference").SingleAsync();
        Assert.Null(stored.ReferenceId);
        Assert.Null(stored.GetReference());
        Assert.Equal("existing", (await context.References.SingleAsync()).Value);
    }

    [Fact]
    public async Task FindImmutableAsync_UsesAlternateKeyExpression()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.AlternateEntities.Add(new AlternateEntity { Code = "alternate", Name = "match" });
        await context.SaveChangesAsync();

        var result = await context.AlternateEntities.ToImmutableEntityRepository(context)
            .FindImmutableAsync("alternate");

        Assert.True(result.Match(() => false, entity => entity.Name == "match"));
    }

    [Fact]
    public async Task FindImmutableAsync_UsesPrimaryAndCompositeKeyExpressions()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        context.Roots.Add(new RootEntity { Id = 23, Name = "primary" });
        context.CompositeEntities.AddRange(
            new CompositeEntity { TenantId = 4, Code = "a", Name = "composite" },
            new CompositeEntity { TenantId = 5, Code = "a", Name = "other tenant" });
        await context.SaveChangesAsync();

        var roots = context.Roots.ToImmutableEntityRepository(context);
        var composites = context.CompositeEntities.ToImmutableEntityRepository(context);
        var primary = await roots.FindImmutableAsync(23);
        var composite = await composites.FindImmutableAsync(4, "a");
        var nonmatchingComposite = await composites.FindImmutableAsync(5, "missing");

        Assert.True(primary.Match(() => false, entity => entity.Name == "primary"));
        Assert.True(composite.Match(() => false, entity => entity.Name == "composite"));
        Assert.True(nonmatchingComposite.Match(() => true, _ => false));
    }

    [Fact]
    public async Task FindImmutableAsync_RejectsEntityWithoutKeys()
    {
        using var database = new TestDatabase();
        using var context = database.CreateContext();
        var repository = context.KeylessEntities.ToImmutableEntityRepository(context);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository.FindImmutableAsync(1));

        Assert.Contains("does not have a primary or alternate key defined", exception.Message);
    }

    private sealed class TestDatabase : IDisposable
    {
        private readonly SqliteConnection _connection = new("DataSource=:memory:");

        public TestDatabase()
        {
            _connection.Open();
            using var context = CreateContext();
            context.Database.EnsureCreated();
        }

        public TestContext CreateContext() =>
            new(new DbContextOptionsBuilder<TestContext>().UseSqlite(_connection).Options);

        public void Dispose() => _connection.Dispose();
    }

    private sealed class TestContext(DbContextOptions<TestContext> options) : DbContext(options)
    {
        public DbSet<RootEntity> Roots => Set<RootEntity>();
        public DbSet<CollectionRootEntity> CollectionRoots => Set<CollectionRootEntity>();
        public DbSet<ChildEntity> Children => Set<ChildEntity>();
        public DbSet<ReferenceEntity> References => Set<ReferenceEntity>();
        public DbSet<AlternateEntity> AlternateEntities => Set<AlternateEntity>();
        public DbSet<CompositeEntity> CompositeEntities => Set<CompositeEntity>();
        public DbSet<KeylessEntity> KeylessEntities => Set<KeylessEntity>();
        public DbSet<ShadowCollectionRootEntity> ShadowCollectionRoots => Set<ShadowCollectionRootEntity>();
        public DbSet<ShadowChildEntity> ShadowChildren => Set<ShadowChildEntity>();
        public DbSet<FieldNavigationRootEntity> FieldNavigationRoots => Set<FieldNavigationRootEntity>();
        public DbSet<FieldNavigationChildEntity> FieldNavigationChildren => Set<FieldNavigationChildEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<CollectionRootEntity>()
                .HasMany(root => root.Children)
                .WithOne()
                .HasForeignKey(child => child.RootId);
            modelBuilder.Entity<CollectionRootEntity>()
                .HasOne(root => root.Reference)
                .WithMany()
                .HasForeignKey(root => root.ReferenceId);
            modelBuilder.Entity<RootEntity>()
                .HasOne(root => root.Reference)
                .WithMany()
                .HasForeignKey(root => root.ReferenceId);
            modelBuilder.Entity<RequiredOwner>()
                .HasOne(root => root.Reference)
                .WithMany()
                .HasForeignKey(root => root.ReferenceId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<NotifyingOwner>()
                .HasChangeTrackingStrategy(ChangeTrackingStrategy.ChangingAndChangedNotifications)
                .HasOne(owner => owner.Reference)
                .WithMany()
                .HasForeignKey(owner => owner.ReferenceId);
            modelBuilder.Entity<ReferenceEntity>()
                .HasMany(reference => reference.Children)
                .WithOne(child => child.Reference)
                .HasForeignKey(child => child.ReferenceId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<OneToOneRoot>()
                .HasOne(root => root.Detail)
                .WithOne()
                .HasForeignKey<OneToOneDetail>(detail => detail.RootId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<RootEntity>().Property<string>("ShadowValue");
            modelBuilder.Entity<ChildEntity>().HasKey(child => new { child.RootId, child.LocalId });
            modelBuilder.Entity<AlternateEntity>().HasAlternateKey(entity => entity.Code);
            modelBuilder.Entity<CompositeEntity>().HasKey(entity => new { entity.TenantId, entity.Code });
            modelBuilder.Entity<StringKeyEntity>().Property(entity => entity.Id).ValueGeneratedNever();
            modelBuilder.Entity<FieldKeyEntity>().Property<int>("_id").ValueGeneratedNever();
            modelBuilder.Entity<FieldKeyEntity>().HasKey("_id");
            modelBuilder.Entity<KeylessEntity>().HasNoKey();
            modelBuilder.Entity<ShadowKeyEntity>().Property<int>("ShadowId");
            modelBuilder.Entity<ShadowKeyEntity>().HasKey("ShadowId");
            modelBuilder.Entity<ShadowCollectionRootEntity>()
                .HasMany(root => root.Children)
                .WithOne()
                .HasForeignKey(child => child.RootId);
            modelBuilder.Entity<ShadowChildEntity>().Property<int>("ShadowId");
            modelBuilder.Entity<ShadowChildEntity>().HasKey("ShadowId");
            modelBuilder.Entity<FieldNavigationRootEntity>()
                .HasMany<FieldNavigationChildEntity>("_children")
                .WithOne()
                .HasForeignKey(child => child.RootId);
            modelBuilder.Entity<FieldNavigationChildEntity>()
                .HasKey(child => new { child.RootId, child.LocalId });
            modelBuilder.Entity<FieldReferenceRootEntity>()
                .HasOne<ReferenceEntity>("_reference")
                .WithMany()
                .HasForeignKey(root => root.ReferenceId);
        }
    }

    private sealed class RootEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int? ReferenceId { get; set; }
        public ReferenceEntity? Reference { get; set; }
    }

    private sealed class RequiredOwner
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int ReferenceId { get; set; }
        public ReferenceEntity Reference { get; set; } = null!;
    }

    private sealed class NotifyingOwner : INotifyPropertyChanging, INotifyPropertyChanged
    {
        private int _id;
        private string _name = "";
        private string? _nullableValue;
        private int? _referenceId;
        private ReferenceEntity? _reference;

        public event PropertyChangingEventHandler? PropertyChanging;
        public event PropertyChangedEventHandler? PropertyChanged;

        public int Id
        {
            get => _id;
            set => SetProperty(ref _id, value);
        }

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        public string? NullableValue
        {
            get => _nullableValue;
            set => SetProperty(ref _nullableValue, value);
        }

        public int? ReferenceId
        {
            get => _referenceId;
            set => SetProperty(ref _referenceId, value);
        }

        public ReferenceEntity? Reference
        {
            get => _reference;
            set => SetProperty(ref _reference, value);
        }

        private void SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = "")
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return;
            }

            PropertyChanging?.Invoke(this, new PropertyChangingEventArgs(propertyName));
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    private sealed class OneToOneRoot
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public OneToOneDetail Detail { get; set; } = null!;
    }

    private sealed class OneToOneDetail
    {
        public int Id { get; set; }
        public int RootId { get; set; }
        public string Value { get; set; } = "";
    }

    private sealed class CollectionRootEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public List<ChildEntity> Children { get; set; } = [];
        public int? ReferenceId { get; set; }
        public ReferenceEntity? Reference { get; set; }
    }

    private sealed class ChildEntity
    {
        public int RootId { get; set; }
        public int LocalId { get; set; }
        public string Value { get; set; } = "";
    }

    private sealed class ReferenceEntity
    {
        public int Id { get; set; }
        public string Value { get; set; } = "";
        public List<ReferenceChild> Children { get; set; } = [];
    }

    private sealed class ReferenceChild
    {
        public int Id { get; set; }
        public int ReferenceId { get; set; }
        public string Value { get; set; } = "";
        public ReferenceEntity Reference { get; set; } = null!;
    }

    private sealed class AlternateEntity
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
    }

    private sealed class CompositeEntity
    {
        public int TenantId { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
    }

    private sealed class StringKeyEntity
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
    }

    private sealed class KeylessEntity
    {
        public int Value { get; set; }
    }

    private sealed class UnregisteredEntity;

    private sealed class FieldKeyEntity(int id)
    {
        private int _id = id;
    }

    private sealed class ShadowKeyEntity
    {
        public string Value { get; set; } = "";
    }

    private sealed class ShadowCollectionRootEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public List<ShadowChildEntity> Children { get; set; } = [];
    }

    private sealed class ShadowChildEntity
    {
        public int RootId { get; set; }
        public string Value { get; set; } = "";
    }

    private sealed class FieldNavigationRootEntity
    {
        private readonly List<FieldNavigationChildEntity> _children = [];

        public int Id { get; set; }
        public string Name { get; set; } = "";

        public void SetChildren(params FieldNavigationChildEntity[] children) =>
            _children.AddRange(children);
    }

    private sealed class FieldNavigationChildEntity
    {
        public int RootId { get; set; }
        public int LocalId { get; set; }
        public string Value { get; set; } = "";
    }

    private sealed class FieldReferenceRootEntity
    {
        private ReferenceEntity? _reference;

        public int Id { get; set; }
        public int? ReferenceId { get; set; }

        public void SetReference(ReferenceEntity reference) => _reference = reference;
        public ReferenceEntity? GetReference() => _reference;
    }
}
