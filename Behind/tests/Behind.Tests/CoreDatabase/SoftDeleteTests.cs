using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Sqlite;
using Behind.Tests.Helpers;
using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CoreDatabase;

public sealed class SoftDeleteTests : IDisposable
{
    private readonly TestDbContextFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private CoreContextSqlite Audited() => _factory.CreateAuditedContext(AuditActor.Anonymous);

    private async Task SoftDeleteUserAsync(Guid userId, CoreContextSqlite? context = null)
    {
        await using var owned = context is null ? Audited() : null;
        var ctx = context ?? owned!;
        await ctx.GetRepository<HumanUser, Guid>().DeleteAsync(userId);
        await ctx.SaveChangesAsync();
    }

    private async Task HardDeleteUserAsync(Guid userId)
    {
        await using var ctx = Audited();
        await ctx.GetHardDeleteRepository<HumanUser, Guid>().HardDeleteAsync(userId);
        await ctx.SaveChangesAsync();
    }

    private static Task<bool> UserExistsAsync(CoreContextSqlite ctx, Guid userId) =>
        ctx.Users.AnyAsync(u => EF.Property<Guid>(u, "Id") == userId);

    private static Task<bool> UserRowExistsAsync(CoreContextSqlite ctx, Guid userId) =>
        ctx.Users.IgnoreQueryFilters().AnyAsync(u => EF.Property<Guid>(u, "Id") == userId);

    private async Task<List<AuditLogEntry.AuditAction>> ActionsAsync(string entityName, Guid key)
    {
        await using var ctx = _factory.CreateContext();
        return await ctx.AuditLogEntries
            .Where(a => a.EntityName == entityName && a.EntityKey == key.ToString())
            .Select(a => a.Action)
            .ToListAsync();
    }

    [Fact]
    public async Task Delete_User_KeepsTheRow_AndRecordsDeletedAuditEntry()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "soft@test.com");

        await SoftDeleteUserAsync(userId);

        await using var verify = _factory.CreateContext();
        Assert.True(await UserRowExistsAsync(verify, userId));
        Assert.Contains(await ActionsAsync("User", userId), a => a is AuditLogEntry.Deleted);
    }

    [Fact]
    public async Task Delete_User_HidesUserFromDefaultQueries()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "hidden@test.com");

        await SoftDeleteUserAsync(userId);

        await using var verify = _factory.CreateContext();
        Assert.False(await UserExistsAsync(verify, userId));
    }

    [Fact]
    public async Task User_WithoutDeletedAuditEntry_StaysVisible()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "visible@test.com");
        await DatabaseSeedHelper.SeedAuditLogEntryAsync(seed);

        Assert.True(await UserExistsAsync(seed, userId));
        var user = await seed.Users.SingleAsync(u => EF.Property<Guid>(u, "Id") == userId);
        Assert.False(await seed.Entry(user).IsDeletedAsync());
    }

    [Fact]
    public async Task Delete_User_CascadesToItsEmails()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "primary@test.com");
        await DatabaseSeedHelper.SeedEmailAsync(seed, userId, "secondary@test.com");

        await SoftDeleteUserAsync(userId);

        await using var verify = _factory.CreateContext();
        Assert.False(await verify.Emails.AnyAsync(e => EF.Property<Guid>(e, "UserId") == userId));
        Assert.Equal(
            2,
            await verify.Emails.IgnoreQueryFilters().CountAsync(e => EF.Property<Guid>(e, "UserId") == userId));
    }

    [Fact]
    public async Task Delete_User_WithTrackedEmails_CascadesToThem()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "tracked@test.com");

        await using (var ctx = Audited())
        {
            await ctx.Emails.Where(e => EF.Property<Guid>(e, "UserId") == userId).ToListAsync();
            await SoftDeleteUserAsync(userId, ctx);
        }

        await using var verify = _factory.CreateContext();
        Assert.False(await verify.Emails.AnyAsync(e => EF.Property<Guid>(e, "UserId") == userId));
    }

    [Fact]
    public async Task Delete_User_PhysicallyRemovesItsNonSoftDeletableDependents()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "sessions@test.com");
        var session = new ValidSession(
            AccessToken.Create(new GuestUser(None), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(15)),
            RefreshToken.Create(new GuestUser(None), DateTimeOffset.UtcNow, TimeSpan.FromDays(7)),
            "10.0.0.1",
            "agent");
        var sessionId = await DatabaseSeedHelper.SeedSessionAsync(seed, session, userId);

        await SoftDeleteUserAsync(userId);

        await using var verify = _factory.CreateContext();
        Assert.False(await verify.Set<ValidSession>().AnyAsync(s => EF.Property<Guid>(s, "Id") == sessionId));
    }

    [Fact]
    public async Task IncludeDeleted_ShowsDeletedRecords_UntilScopeIsDisposed()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "admin-view@test.com");
        await SoftDeleteUserAsync(userId);

        await using var ctx = _factory.CreateContext();

        using (ctx.SoftDelete.IncludeDeleted())
        {
            Assert.True(await UserExistsAsync(ctx, userId));
            Assert.True(await ctx.Emails.AnyAsync(e => e.Value == "admin-view@test.com"));

            using (ctx.SoftDelete.IncludeDeleted(false))
            {
                Assert.True(await UserExistsAsync(ctx, userId));
            }
        }

        Assert.False(await UserExistsAsync(ctx, userId));
    }

    [Fact]
    public async Task IncludeDeleted_OnOneContext_DoesNotAffectAnotherContext()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "isolated@test.com");
        await SoftDeleteUserAsync(userId);

        await using var admin = _factory.CreateContext();
        await using var regular = _factory.CreateContext();

        using (admin.SoftDelete.IncludeDeleted())
        {
            Assert.True(await UserExistsAsync(admin, userId));
            Assert.False(await UserExistsAsync(regular, userId));
        }
    }

    [Theory]
    [InlineData(typeof(Grant))]
    [InlineData(typeof(UserRole))]
    public async Task Delete_Aggregate_IsSoftDeletedAndVisibleWithSwitch(Type aggregate)
    {
        await using var seed = _factory.CreateContext();
        var id = aggregate == typeof(Grant)
            ? await DatabaseSeedHelper.SeedGrantAsync(seed, "to-delete")
            : await DatabaseSeedHelper.SeedUserRoleAsync(seed, "to-delete");

        await using (var ctx = Audited())
        {
            await (aggregate == typeof(Grant)
                ? ctx.GetRepository<Grant, Guid>().DeleteAsync(id)
                : ctx.GetRepository<UserRole, Guid>().DeleteAsync(id));
            await ctx.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        Assert.False(await verify.Grants.AnyAsync(g => g.Name == "to-delete"));
        Assert.False(await verify.Roles.AnyAsync(r => r.Name == "to-delete"));

        using (verify.SoftDelete.IncludeDeleted())
        {
            var found = aggregate == typeof(Grant)
                ? await verify.Grants.AnyAsync(g => g.Name == "to-delete")
                : await verify.Roles.AnyAsync(r => r.Name == "to-delete");
            Assert.True(found);
        }
    }

    [Fact]
    public async Task HardDelete_User_RemovesTheRowPermanently_AndAuditsIt()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "purge@test.com");

        await HardDeleteUserAsync(userId);

        await using var verify = _factory.CreateContext();
        using (verify.SoftDelete.IncludeDeleted())
        {
            Assert.False(await UserRowExistsAsync(verify, userId));
        }

        var actions = await ActionsAsync("User", userId);
        Assert.Contains(actions, a => a is AuditLogEntry.HardDeleted);
        Assert.DoesNotContain(actions, a => a is AuditLogEntry.Deleted);
    }

    [Fact]
    public async Task HardDelete_User_PermanentlyRemovesItsEmails_AndAuditsThem()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "purge-emails@test.com");
        var emailId = await DatabaseSeedHelper.SeedEmailAsync(seed, userId, "purge-second@test.com");

        await HardDeleteUserAsync(userId);

        await using var verify = _factory.CreateContext();
        using (verify.SoftDelete.IncludeDeleted())
        {
            Assert.False(await verify.Emails.AnyAsync(e => EF.Property<Guid>(e, "UserId") == userId));
        }

        Assert.Contains(await ActionsAsync("Email", emailId), a => a is AuditLogEntry.HardDeleted);
    }

    [Fact]
    public async Task HardDelete_AfterSoftDelete_RemovesTheRow_AndKeepsBothAuditEntries()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "two-step@test.com");
        var emailId = await DatabaseSeedHelper.SeedEmailAsync(seed, userId, "two-step-second@test.com");
        await SoftDeleteUserAsync(userId);

        await HardDeleteUserAsync(userId);

        await using var verify = _factory.CreateContext();
        using (verify.SoftDelete.IncludeDeleted())
        {
            Assert.False(await UserRowExistsAsync(verify, userId));
            Assert.False(await verify.Emails.AnyAsync(e => EF.Property<Guid>(e, "Id") == emailId));
        }

        var actions = await ActionsAsync("User", userId);
        Assert.Contains(actions, a => a is AuditLogEntry.Deleted);
        Assert.Contains(actions, a => a is AuditLogEntry.HardDeleted);
        Assert.Contains(await ActionsAsync("Email", emailId), a => a is AuditLogEntry.HardDeleted);
    }

    [Fact]
    public async Task HardDelete_UserReferencedByAuditEntries_IsRejected()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "attributed@test.com");
        await DatabaseSeedHelper.SeedAuditLogEntryAsync(seed, userId);

        await Assert.ThrowsAsync<DbUpdateException>(() => HardDeleteUserAsync(userId));

        await using var verify = _factory.CreateContext();
        Assert.True(await UserExistsAsync(verify, userId));
    }

    [Fact]
    public async Task HardDelete_ByAggregate_RemovesTheRowPermanently()
    {
        await using var seed = _factory.CreateContext();
        var grantId = await DatabaseSeedHelper.SeedGrantAsync(seed, "purge-grant");

        await using (var ctx = Audited())
        {
            var grant = await ctx.Grants.SingleAsync(g => g.Name == "purge-grant");
            ctx.GetHardDeleteRepository<Grant, Guid>().HardDelete(grant);
            await ctx.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        using (verify.SoftDelete.IncludeDeleted())
        {
            Assert.False(await verify.Grants.AnyAsync(g => g.Name == "purge-grant"));
        }

        Assert.Contains(await ActionsAsync("Grant", grantId), a => a is AuditLogEntry.HardDeleted);
    }

    [Fact]
    public async Task HardDelete_DoesNotLeakIntoLaterSoftDeletesOnTheSameContext()
    {
        await using var seed = _factory.CreateContext();
        var purgedId = await DatabaseSeedHelper.SeedGrantAsync(seed, "purged");
        var keptId = await DatabaseSeedHelper.SeedGrantAsync(seed, "soft-kept");

        await using (var ctx = Audited())
        {
            await ctx.GetHardDeleteRepository<Grant, Guid>().HardDeleteAsync(purgedId);
            await ctx.SaveChangesAsync();

            await ctx.GetRepository<Grant, Guid>().DeleteAsync(keptId);
            await ctx.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        using (verify.SoftDelete.IncludeDeleted())
        {
            Assert.False(await verify.Grants.AnyAsync(g => g.Name == "purged"));
            Assert.True(await verify.Grants.AnyAsync(g => g.Name == "soft-kept"));
        }
    }

    [Fact]
    public async Task Delete_User_IsAuditedAsDeleted_NotAsUpdate()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "audited@test.com");

        await SoftDeleteUserAsync(userId);

        var actions = await ActionsAsync("User", userId);
        Assert.Contains(actions, a => a is AuditLogEntry.Deleted);
        Assert.DoesNotContain(actions, a => a is AuditLogEntry.Updated);
    }

    [Fact]
    public void SaveChanges_Synchronously_IsNotSupported()
    {
        using var ctx = _factory.CreateContext();

        Assert.Throws<NotSupportedException>(() => ctx.SaveChanges());
    }

    [Fact]
    public async Task CancelSoftDeletes_CancelsOnlySoftDeletions()
    {
        await using var seed = _factory.CreateContext();
        var softId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "cancel-soft@test.com");
        var hardId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "keep-hard@test.com");

        await using var context = _factory.CreateContext();
        using (context.SoftDelete.IncludeDeleted())
        {
            var soft = await context.Users.SingleAsync(user => EF.Property<Guid>(user, "Id") == softId);
            var hard = await context.Users.SingleAsync(user => EF.Property<Guid>(user, "Id") == hardId);
            context.Remove(soft);
            context.HardDelete(hard);

            context.CancelSoftDeletes();

            Assert.Equal(EntityState.Unchanged, context.Entry(soft).State);
            Assert.Equal(EntityState.Deleted, context.Entry(hard).State);
            Assert.True(context.Entry(hard).IsHardDeleted);
        }
    }

    [Fact]
    public async Task InDeletionStateAndEntryIsDeletedAsyncReflectTheAuditHistory()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "deletion-state@test.com");
        await SoftDeleteUserAsync(userId);

        await using var context = _factory.CreateContext();
        using (context.SoftDelete.IncludeDeleted())
        {
            var deleted = await context.Users.IgnoreQueryFilters()
                .InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Deleted)
                .SingleAsync(user => EF.Property<Guid>(user, "Id") == userId);

            Assert.True(await context.Entry(deleted).IsDeletedAsync());
            Assert.Empty(await context.Users.IgnoreQueryFilters()
                .InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Active)
                .Where(user => EF.Property<Guid>(user, "Id") == userId)
                .ToListAsync());
        }
    }

    [Fact]
    public async Task EntryMarksAreScopedToSoftDeleteContexts()
    {
        await using var context = _factory.CreateContext();
        var grant = new Grant("marks");
        context.Grants.Add(grant);
        var entry = context.Entry(grant);
        Assert.False(entry.IsHardDeleted);
        Assert.False(entry.IsRestored);
        context.HardDeletes.Mark(grant);
        context.Restores.Mark(grant);
        Assert.True(entry.IsHardDeleted);
        Assert.True(entry.IsRestored);
        context.HardDeletes.Clear();
        context.Restores.Clear();
        Assert.False(entry.IsHardDeleted);
        Assert.False(entry.IsRestored);

        await using var plain = new PlainContext();
        var plainEntry = plain.Entry(new Grant("plain"));
        Assert.False(plainEntry.IsHardDeleted);
        Assert.False(plainEntry.IsRestored);
        Assert.False(await plainEntry.IsDeletedAsync());
    }

    [Fact]
    public async Task CancelSoftDeletesAfterCascadeKeepsSoftRowsButDeletesNonSoftDependents()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "cancel-cascade@test.com");
        var session = new ValidSession(
            AccessToken.Create(new GuestUser(None)), RefreshToken.Create(new GuestUser(None)), "10.0.0.1", "agent");
        var sessionId = await DatabaseSeedHelper.SeedSessionAsync(seed, session, userId);

        await using var context = _factory.CreateContext();
        var user = await context.Users.SingleAsync(u => EF.Property<Guid>(u, "Id") == userId);
        context.Remove(user);
        await context.ExpandCascadingDeletesAsync();
        Assert.Contains(context.ChangeTracker.Entries<Email>(), e => e.State == EntityState.Deleted);
        context.CancelSoftDeletes();
        Assert.Equal(EntityState.Unchanged, context.Entry(user).State);
        Assert.All(context.ChangeTracker.Entries<Email>(), e => Assert.Equal(EntityState.Unchanged, e.State));
        Assert.Equal(EntityState.Deleted, context.ChangeTracker.Entries<ValidSession>().Single().State);
        await context.SaveChangesAsync();

        await using var verify = _factory.CreateContext();
        Assert.True(await UserExistsAsync(verify, userId));
        Assert.True(await verify.Emails.AnyAsync(e => EF.Property<Guid>(e, "UserId") == userId));
        Assert.False(await verify.Sessions.AnyAsync(s => EF.Property<Guid>(s, "Id") == sessionId));
    }

    [Fact]
    public async Task RestoreCascadeDoesNotRestorePreviouslyDeletedDependent()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "restore-cascade@test.com");
        var earlierEmailId = await DatabaseSeedHelper.SeedEmailAsync(seed, userId, "earlier@test.com");
        var earlier = new FixedTimeProvider(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var later = new FixedTimeProvider(new DateTimeOffset(2025, 1, 2, 0, 0, 0, TimeSpan.Zero));
        await using (var context = _factory.CreateAuditedContext(AuditActor.Anonymous, earlier))
        {
            await context.GetRepository<Email, Guid>().DeleteAsync(earlierEmailId);
            await context.SaveChangesAsync();
        }
        await using (var context = _factory.CreateAuditedContext(AuditActor.Anonymous, later))
        {
            await context.GetRepository<HumanUser, Guid>().DeleteAsync(userId);
            await context.SaveChangesAsync();
        }

        await using (var context = Audited())
        {
            await context.GetRestoreRepository<HumanUser, Guid>().RestoreAsync(userId);
            await context.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        Assert.True(await UserExistsAsync(verify, userId));
        Assert.True(await verify.Emails.AnyAsync(e => e.Value == "restore-cascade@test.com"));
        Assert.False(await verify.Emails.AnyAsync(e => EF.Property<Guid>(e, "Id") == earlierEmailId));
        Assert.Single(await ActionsAsync("User", userId), a => a is AuditLogEntry.Restored);
        Assert.DoesNotContain(await ActionsAsync("Email", earlierEmailId), a => a is AuditLogEntry.Restored);
    }

    [Fact]
    public async Task HardDeleteMissingKeyLeavesExistingRowsAndAuditUnchanged()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedGrantAsync(seed, "keep-after-missing");
        var missing = Guid.NewGuid();
        await using (var context = Audited())
        {
            await context.GetHardDeleteRepository<Grant, Guid>().HardDeleteAsync(missing);
            await context.SaveChangesAsync();
        }
        await using var verify = _factory.CreateContext();
        Assert.True(await verify.Grants.AnyAsync(g => EF.Property<Guid>(g, "Id") == id));
        Assert.Empty(await ActionsAsync("Grant", missing));
        Assert.Empty(await ActionsAsync("Grant", id));
    }

    [Fact]
    public async Task RestoreMissingKeyLeavesExistingRowsAndAuditUnchanged()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "keep-after-missing-restore@test.com");
        var missing = Guid.NewGuid();

        await using (var context = Audited())
        {
            await context.GetRestoreRepository<HumanUser, Guid>().RestoreAsync(missing);
            await context.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        Assert.True(await UserExistsAsync(verify, id));
        Assert.Empty(await ActionsAsync("User", missing));
        Assert.Empty(await ActionsAsync("User", id));
    }

    [Fact]
    public async Task SoftDeleteOperationsRequireSupportingContext()
    {
        await using var context = new PlainContext();
        var grant = new Grant("plain");

        var hardDelete = Assert.Throws<InvalidOperationException>(() => context.HardDelete(grant));
        var hardDeleteByKey = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.HardDeleteByKeyAsync<Grant>([Guid.NewGuid()]));
        var restore = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.RestoreByKeyAsync<Grant>([Guid.NewGuid()]));

        Assert.Equal("PlainContext does not support soft delete.", hardDelete.Message);
        Assert.Equal(hardDelete.Message, hardDeleteByKey.Message);
        Assert.Equal(hardDelete.Message, restore.Message);
        Assert.Equal(EntityState.Detached, context.Entry(grant).State);
    }

    [Fact]
    public async Task MissingKeyOperationsRestoreTheIncludeDeletedScope()
    {
        await using var context = Audited();
        Assert.False(context.SoftDelete.IncludesDeleted);

        await context.HardDeleteByKeyAsync<Grant>([Guid.NewGuid()]);
        Assert.False(context.SoftDelete.IncludesDeleted);
        await context.RestoreByKeyAsync<Grant>([Guid.NewGuid()]);
        Assert.False(context.SoftDelete.IncludesDeleted);

        using (context.SoftDelete.IncludeDeleted())
        {
            await context.HardDeleteByKeyAsync<Grant>([Guid.NewGuid()]);
            await context.RestoreByKeyAsync<Grant>([Guid.NewGuid()]);
            Assert.True(context.SoftDelete.IncludesDeleted);
        }
        Assert.False(context.SoftDelete.IncludesDeleted);
    }

    [Fact]
    public async Task RestoreNonSoftDeletableSessionDoesNotMarkOrRemoveIt()
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "restore-session@test.com");
        var session = new ValidSession(
            AccessToken.Create(new GuestUser(None)), RefreshToken.Create(new GuestUser(None)), "10.0.0.1", "agent");
        var sessionId = await DatabaseSeedHelper.SeedSessionAsync(seed, session, userId);

        await using (var context = Audited())
        {
            await context.RestoreByKeyAsync<ValidSession>([sessionId]);
            var entry = Assert.Single(context.ChangeTracker.Entries<ValidSession>());
            Assert.False(entry.IsSoftDeletable);
            Assert.False(entry.IsRestored);
            Assert.Equal(EntityState.Unchanged, entry.State);
            await context.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        Assert.True(await verify.Sessions.AnyAsync(s => EF.Property<Guid>(s, "Id") == sessionId));
    }

    [Fact]
    public async Task RestoreActiveUserDoesNotMarkOrAuditUserOrDependents()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "restore-active@test.com");

        await using (var context = Audited())
        {
            var user = await context.Users.SingleAsync(u => EF.Property<Guid>(u, "Id") == id);
            await context.RestoreByKeyAsync<HumanUser>([id]);
            Assert.False(context.Entry(user).IsRestored);
            Assert.Empty(context.ChangeTracker.Entries<Email>());
            await context.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        Assert.True(await verify.Users.IgnoreQueryFilters()
            .InDeletionState(verify, AbstractCoreContext.DeletionRecorded, DeletionState.Active)
            .AnyAsync(u => EF.Property<Guid>(u, "Id") == id));
        Assert.False(await verify.Users.IgnoreQueryFilters()
            .InDeletionState(verify, AbstractCoreContext.DeletionRecorded, DeletionState.Deleted)
            .AnyAsync(u => EF.Property<Guid>(u, "Id") == id));
        Assert.Empty(await ActionsAsync("User", id));
    }

    [Fact]
    public async Task RestoreCascadeMarksAndRestoresDependentsDeletedWithUser()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "restore-together@test.com");
        var emailId = await DatabaseSeedHelper.SeedEmailAsync(seed, id, "restore-together-second@test.com");
        await SoftDeleteUserAsync(id);

        await using (var context = Audited())
        {
            await context.RestoreByKeyAsync<HumanUser>([id]);
            var user = context.ChangeTracker.Entries<HumanUser>().Single(e => e.Property<Guid>("Id").CurrentValue == id);
            var emails = context.ChangeTracker.Entries<Email>().ToArray();
            Assert.True(user.IsRestored);
            Assert.Equal(2, emails.Length);
            Assert.All(emails, email => Assert.True(email.IsRestored));
            await context.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        Assert.True(await UserExistsAsync(verify, id));
        Assert.Equal(2, await verify.Emails.CountAsync(e => EF.Property<Guid>(e, "UserId") == id));
        Assert.Single(await ActionsAsync("Email", emailId), action => action is AuditLogEntry.Restored);
    }

    [Fact]
    public async Task HardDeleteCascadeMarksPreviouslySoftDeletedDependents()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "hard-cascade-marks@test.com");
        await SoftDeleteUserAsync(id);

        await using (var context = Audited())
        {
            await context.HardDeleteByKeyAsync<HumanUser>([id]);
            await context.ExpandCascadingDeletesAsync();
            var emails = context.ChangeTracker.Entries<Email>().ToArray();
            Assert.Single(emails);
            Assert.All(emails, email =>
            {
                Assert.Equal(EntityState.Deleted, email.State);
                Assert.True(email.IsHardDeleted);
            });
            await context.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        Assert.False(await UserRowExistsAsync(verify, id));
        Assert.False(await verify.Emails.IgnoreQueryFilters().AnyAsync(e => EF.Property<Guid>(e, "UserId") == id));
    }

    [Fact]
    public async Task RestoringTwiceLeavesTheSecondRestoreUnmarkedAndUnaudited()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "restore-twice@test.com");
        await SoftDeleteUserAsync(id);
        await using (var context = Audited())
        {
            await context.RestoreByKeyAsync<HumanUser>([id]);
            await context.SaveChangesAsync();
        }

        await using (var context = Audited())
        {
            await context.RestoreByKeyAsync<HumanUser>([id]);
            var entry = Assert.Single(context.ChangeTracker.Entries<HumanUser>());
            Assert.False(entry.IsRestored);
            Assert.False(await entry.IsDeletedAsync());
            await context.SaveChangesAsync();
        }

        Assert.Single(await ActionsAsync("User", id), action => action is AuditLogEntry.Restored);
        await using var verify = _factory.CreateContext();
        Assert.True(await UserExistsAsync(verify, id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CascadeOnOneUserDoesNotChangeAnotherUsersEmails(bool hardDelete)
    {
        await using var seed = _factory.CreateContext();
        var target = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "cascade-target@test.com");
        var other = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "cascade-other@test.com");
        await SoftDeleteUserAsync(target);

        await using (var context = Audited())
        {
            if (hardDelete)
            {
                await context.HardDeleteByKeyAsync<HumanUser>([target]);
            }
            else
            {
                await context.RestoreByKeyAsync<HumanUser>([target]);
            }
            await context.SaveChangesAsync();
        }

        await using var verify = _factory.CreateContext();
        Assert.True(await UserExistsAsync(verify, other));
        Assert.Single(await verify.Emails.Where(e => EF.Property<Guid>(e, "UserId") == other).ToListAsync());
        Assert.Equal(!hardDelete, await UserRowExistsAsync(verify, target));
        Assert.Equal(!hardDelete, await UserExistsAsync(verify, target));
        Assert.Equal(hardDelete ? 0 : 1,
            await verify.Emails.IgnoreQueryFilters().CountAsync(e => EF.Property<Guid>(e, "UserId") == target));
        Assert.Empty(await ActionsAsync("User", other));
    }

    private sealed class PlainContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder builder) => builder.UseSqlite("Data Source=:memory:");

        protected override void OnModelCreating(ModelBuilder builder)
        {
            builder.Entity<Grant>().Property<Guid>("Id");
            builder.Entity<Grant>().HasKey("Id");
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
