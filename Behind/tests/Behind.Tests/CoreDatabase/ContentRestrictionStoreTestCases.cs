using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Auditing;
using Behind.Forum.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CoreDatabase;

internal static class ContentRestrictionStoreTestCases
{
    public static async Task Run(AbstractCoreContext context, AuditActor actor)
    {
        foreach (var age in new[] { 0, 18, 21 })
        {
            await CopiesLatestAndAuditsOnlyWhenSaved(context, age, actor);
        }

        await DeletedLatestNeverFallsBackToHistory(context);
        await DeletedDuplicateDoesNotConflict(context);
        await LatestVersionIsSelectedBeforeEntityScope(context);
        await NoDirectAssignmentDoesNotCopyInheritedPolicy(context);
        await MultipleActiveSourcesFail(context);
        foreach (var age in new[] { -1, ContentAgePolicy.MaximumAge + 1 })
        {
            await InvalidSourceFails(context, age);
        }

        foreach (var deleted in new[] { false, true })
        {
            await TargetHistoryFails(context, deleted);
        }

        await PendingRestrictionsFail(context);
        await CancellationAndRollbackLeaveNoCopy(context);
        await InvalidArgumentsAndMissingTransactionFail(context);
    }

    private static ContentRestriction Add(
        AbstractCoreContext context, string type, Guid entityId, int age, Guid key, long version = 1)
    {
        var restriction = new ContentRestriction(type, age);
        context.ContentRestrictions.Add(restriction);
        context.Entry(restriction).StampVersionedKey(key, version);
        context.Entry(restriction).Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue = entityId;
        return restriction;
    }

    private static Task<Option<int>> Copy(
        AbstractCoreContext context, Guid source, Guid target, CancellationToken cancellationToken = default) =>
        ((IContentRestrictionStore)context).StageCopyContentRestriction(
            nameof(ForumBoard), source, target, cancellationToken);

    private static async Task CopiesLatestAndAuditsOnlyWhenSaved(AbstractCoreContext context, int age, AuditActor actor)
    {
        context.ChangeTracker.Clear();
        var source = Guid.NewGuid();
        var target = Guid.NewGuid();
        var sourceKey = Guid.NewGuid();
        await using var transaction = await context.Database.BeginTransactionAsync();
        Add(context, nameof(ForumBoard), source, 12, sourceKey);
        Add(context, nameof(ForumBoard), source, age, sourceKey, 2);
        await context.SaveChangesAsync();
        context.HiddenContentIds = [source, target];

        Assert.Equal(Some(age), await Copy(context, source, target));

        var staged = Assert.Single(context.ChangeTracker.Entries<ContentRestriction>(),
            entry => entry.State == EntityState.Added);
        Assert.NotEqual(sourceKey, staged.VersionedId.Key);
        Assert.Equal(1, staged.VersionedId.Version);
        Assert.Equal(target, staged.Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue);
        Assert.Equal(age, staged.Entity.MinimumAge);
        var auditKey = $"{staged.VersionedId.Key}:1";
        Assert.False(await context.ContentRestrictions.AnyAsync(item =>
            EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == target));
        Assert.False(await context.AuditLogEntries.AnyAsync(item =>
            item.EntityName == nameof(ContentRestriction) && item.EntityKey == auditKey));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, target));
        await context.SaveChangesAsync();
        await transaction.CommitAsync();
        context.HiddenContentIds = [];
        var audit = Assert.Single(await context.AuditLogEntries.Where(item =>
            item.EntityName == nameof(ContentRestriction) && item.EntityKey == auditKey)
            .ToListAsync());
        Assert.IsType<AuditLogEntry.Created>(audit.Action);
        Assert.Equal(TimeSpan.Zero, audit.Timestamp.Offset);
        Assert.Equal(actor.UserId, context.Entry(audit).Property<Guid?>("UserId").CurrentValue.ToOption());
        Assert.Equal(actor.BehalfOfId, context.Entry(audit).Property<Guid?>("BehalfOfId").CurrentValue.ToOption());
        Assert.Equal(1, await context.ContentRestrictions.CountAsync(item =>
            EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == target));
        context.ChangeTracker.Clear();
    }

    private static async Task DeletedLatestNeverFallsBackToHistory(AbstractCoreContext context)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var source = Guid.NewGuid();
        var key = Guid.NewGuid();
        Add(context, nameof(ForumBoard), source, 12, key);
        var latest = Add(context, nameof(ForumBoard), source, 18, key, 2);
        await context.SaveChangesAsync();
        context.Remove(latest);
        await context.SaveChangesAsync();

        using (context.SoftDelete.IncludeDeleted())
        {
            Assert.Equal(None, await Copy(context, source, Guid.NewGuid()));
        }

        Assert.DoesNotContain(context.ChangeTracker.Entries<ContentRestriction>(), entry => entry.State == EntityState.Added);
        context.Restores.Mark(latest);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, Guid.NewGuid()));
        await context.SaveChangesAsync();
        Assert.Equal(Some(18), await Copy(context, source, Guid.NewGuid()));
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }

    private static async Task DeletedDuplicateDoesNotConflict(AbstractCoreContext context)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var source = Guid.NewGuid();
        var deleted = Add(context, nameof(ForumBoard), source, 12, Guid.NewGuid());
        Add(context, nameof(ForumBoard), source, 18, Guid.NewGuid());
        await context.SaveChangesAsync();
        context.Remove(deleted);
        await context.SaveChangesAsync();
        Assert.Equal(Some(18), await Copy(context, source, Guid.NewGuid()));
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }

    private static async Task LatestVersionIsSelectedBeforeEntityScope(AbstractCoreContext context)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var source = Guid.NewGuid();
        var key = Guid.NewGuid();
        Add(context, nameof(ForumBoard), source, 12, key);
        Add(context, nameof(ForumBoard), Guid.NewGuid(), 18, key, 2);
        await context.SaveChangesAsync();
        Assert.Equal(None, await Copy(context, source, Guid.NewGuid()));
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }

    private static async Task NoDirectAssignmentDoesNotCopyInheritedPolicy(AbstractCoreContext context)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var parent = Guid.NewGuid();
        var source = Guid.NewGuid();
        var category = new ForumBoardCategory("Restricted category");
        context.Add(category).StampVersionedKey(parent, 1);
        var board = new ForumBoard("Child board", "", null) { Category = Some(category) };
        context.Add(board).StampVersionedKey(source, 1);
        context.Entry(board).Property<Guid?>("CategoryId").CurrentValue = parent;
        Add(context, nameof(ForumBoardCategory), parent, 18, Guid.NewGuid());
        await context.SaveChangesAsync();
        Assert.Contains(source, await context.InheritContentRestrictions([parent]));
        Assert.Equal(None, await Copy(context, source, Guid.NewGuid()));
        Assert.Equal(None, await Copy(context, Guid.NewGuid(), Guid.NewGuid()));
        Assert.DoesNotContain(context.ChangeTracker.Entries<ContentRestriction>(), entry => entry.State == EntityState.Added);
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }

    private static async Task MultipleActiveSourcesFail(AbstractCoreContext context)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var source = Guid.NewGuid();
        Add(context, nameof(ForumBoard), source, 18, Guid.NewGuid());
        Add(context, nameof(ForumBoard), source, 18, Guid.NewGuid());
        await context.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, Guid.NewGuid()));
        Assert.DoesNotContain(context.ChangeTracker.Entries<ContentRestriction>(), entry => entry.State == EntityState.Added);
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }

    private static async Task InvalidSourceFails(AbstractCoreContext context, int age)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var source = Guid.NewGuid();
        Add(context, nameof(ForumBoard), source, age, Guid.NewGuid());
        await context.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, Guid.NewGuid()));
        Assert.DoesNotContain(context.ChangeTracker.Entries<ContentRestriction>(), entry => entry.State == EntityState.Added);
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }

    private static async Task TargetHistoryFails(AbstractCoreContext context, bool deleted)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var source = Guid.NewGuid();
        var target = Guid.NewGuid();
        Add(context, nameof(ForumBoard), source, 18, Guid.NewGuid());
        var collision = Add(context, nameof(ForumBoard), target, 0, Guid.NewGuid());
        await context.SaveChangesAsync();
        if (deleted)
        {
            context.Remove(collision);
            await context.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, target));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, Guid.NewGuid(), target));
        Assert.DoesNotContain(context.ChangeTracker.Entries<ContentRestriction>(), entry => entry.State == EntityState.Added);
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }

    private static async Task PendingRestrictionsFail(AbstractCoreContext context)
    {
        await using var transaction = await context.Database.BeginTransactionAsync();
        var source = Guid.NewGuid();
        var target = Guid.NewGuid();
        var pending = Add(context, nameof(ForumBoard), source, 18, Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, target));
        await context.SaveChangesAsync();
        context.Remove(pending);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, target));
        context.Entry(pending).State = EntityState.Unchanged;
        Add(context, nameof(ForumBoard), target, 0, Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, target));
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }

    private static async Task CancellationAndRollbackLeaveNoCopy(AbstractCoreContext context)
    {
        var source = Guid.NewGuid();
        var target = Guid.NewGuid();
        var sourceKey = Guid.NewGuid();
        var targetKey = Guid.Empty;
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            Add(context, nameof(ForumBoard), source, 18, sourceKey);
            await context.SaveChangesAsync();
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Copy(context, source, target, cancellation.Token));
            Assert.DoesNotContain(context.ChangeTracker.Entries<ContentRestriction>(), entry => entry.State == EntityState.Added);
            Assert.Equal(Some(18), await Copy(context, source, target));
            targetKey = Assert.Single(context.ChangeTracker.Entries<ContentRestriction>(),
                entry => entry.State == EntityState.Added).VersionedId.Key;
            await context.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        context.ChangeTracker.Clear();
        Assert.False(await context.ContentRestrictions.IgnoreQueryFilters().AnyAsync(item =>
            EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == source
            || EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == target));
        Assert.False(await context.AuditLogEntries.AnyAsync(item =>
            item.EntityName == nameof(ContentRestriction)
            && (item.EntityKey == $"{sourceKey}:1" || item.EntityKey == $"{targetKey}:1")));
    }

    private static async Task InvalidArgumentsAndMissingTransactionFail(AbstractCoreContext context)
    {
        var source = Guid.NewGuid();
        var target = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Copy(context, source, target));
        await using var transaction = await context.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => Copy(context, Guid.Empty, target));
        await Assert.ThrowsAsync<ArgumentException>(() => Copy(context, source, Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => Copy(context, source, source));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            ((IContentRestrictionStore)context).StageCopyContentRestriction("Unknown", source, target));
        await transaction.RollbackAsync();
        context.ChangeTracker.Clear();
    }
}
