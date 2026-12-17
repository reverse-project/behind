using Behind.Common.Database;
using Behind.Common.Database.Implementation;
using Behind.Common.Scheduling;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Converters;
using Behind.Core.Domain;
using Behind.Tests.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CommonDatabase;

public sealed class DatabaseBranchGapTests : IDisposable
{
    private readonly TestDbContextFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ImmutableRepository_FindUsesAlternateKey()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedGrantAsync(seed, "alternate-key");
        await using var context = _factory.CreateContext();
        var found = await context.Grants.ToImmutableEntityRepository(context).FindImmutableAsync("alternate-key");
        Assert.True(found.Match(() => false,
            grant => context.Entry(grant).Property<Guid>("Id").CurrentValue == id));
    }

    [Fact]
    public async Task ImmutableRepository_MissingKeyReturnsNone()
    {
        await using var context = _factory.CreateContext();
        var found = await context.Grants.ToImmutableEntityRepository(context)
            .FindImmutableAsync("missing-key");
        Assert.True(found.Match(() => true, _ => false));
    }

    [Fact]
    public async Task ImmutableRepository_AddAndRemoveGrant()
    {
        await using var context = _factory.CreateContext();
        var repository = context.Grants.ToImmutableEntityRepository(context);
        var grant = new Grant("add-and-remove");
        await repository.AddImmutableAsync(grant);
        await context.SaveChangesAsync();
        repository.RemoveImmutable(grant);
        await context.SaveChangesAsync();
        Assert.False(await context.Grants.AnyAsync(g => g.Name == "add-and-remove"));
    }

    [Fact]
    public async Task ImmutableUpdate_ByKeyRejectsWrongCountAndMissingEntity()
    {
        await using var context = _factory.CreateContext();
        Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable<Grant>([], new Grant("too-few")));
        Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable<Grant>([Guid.NewGuid()], new Grant("missing")));
    }

    [Fact]
    public async Task ImmutableUpdate_ByKeyUpdatesTrackedGrant()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedGrantAsync(seed, "before");
        await using var context = _factory.CreateContext();
        var replacement = new Grant("after");
        context.UpdateImmutable([id], replacement);
        await context.SaveChangesAsync();
        Assert.Equal("after", context.Entry(replacement).Property<string>(nameof(Grant.Name)).CurrentValue);
    }

    [Fact]
    public async Task ImmutableUpdate_UntrackedEntityThrows()
    {
        await using var context = _factory.CreateContext();
        Assert.Throws<InvalidOperationException>(() =>
            context.UpdateImmutable(new Grant("untracked")));
    }

    [Fact]
    public async Task SoftDelete_RestoreByKeyMakesDeletedGrantVisibleAgain()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedGrantAsync(seed, "restore-me");
        await using (var audited = _factory.CreateAuditedContext(AuditActor.Anonymous))
        {
            await audited.GetRepository<Grant, Guid>().DeleteAsync(id);
            await audited.SaveChangesAsync();
        }

        await using var context = _factory.CreateAuditedContext(AuditActor.Anonymous);
        Assert.False(await context.Grants.AnyAsync(g => g.Name == "restore-me"));
        await context.RestoreByKeyAsync<Grant>([id]);
        await context.SaveChangesAsync();
        Assert.True(await context.Grants.AnyAsync(g => g.Name == "restore-me"));
    }

    [Fact]
    public async Task InDeletionStateSelectsDeletedAndActiveRows()
    {
        await using var seed = _factory.CreateContext();
        var id = await DatabaseSeedHelper.SeedGrantAsync(seed, "deleted-state");
        await using (var audited = _factory.CreateAuditedContext(AuditActor.Anonymous))
        {
            await audited.GetRepository<Grant, Guid>().DeleteAsync(id);
            await audited.SaveChangesAsync();
        }
        await using var context = _factory.CreateContext();
        var deleted = await context.Grants
            .InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Deleted)
            .IgnoreQueryFilters()
            .CountAsync(g => g.Name == "deleted-state");
        var active = await context.Grants
            .InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Active)
            .CountAsync(g => g.Name == "deleted-state");
        Assert.Equal(1, deleted);
        Assert.Equal(0, active);
    }

    [Fact]
    public void EFMetadataExposesConvertersAndSoftDelete()
    {
        using var context = _factory.CreateContext();
        var grant = context.Model.FindEntityType(typeof(Grant))!;
        var email = context.Model.FindEntityType(typeof(Email))!;
        var wall = context.Model.FindEntityType(typeof(WallOfShameEntry))!;
        Assert.True(grant.IsSoftDeletable);
        Assert.NotNull(email.FindProperty(nameof(Email.ConfirmedAt))!.GetValueConverter());
        Assert.NotNull(wall.FindProperty(nameof(WallOfShameEntry.Reason))!.GetValueConverter());
    }

    [Fact]
    public async Task SoftDeleteEntryHelpersCoverMarksCancellationAndMissingKeys()
    {
        await using var context = _factory.CreateContext();
        var grant = new Grant("entry-soft-delete");
        context.Grants.Add(grant);
        await context.SaveChangesAsync();

        var entry = context.Entry(grant);
        Assert.True(entry.IsSoftDeletable);
        Assert.False(entry.IsHardDeleted);
        Assert.False(entry.IsRestored);
        Assert.False(await entry.IsDeletedAsync());

        entry.State = EntityState.Deleted;
        context.CancelSoftDeletes();
        Assert.Equal(EntityState.Unchanged, entry.State);

        context.HardDeletes.Mark(grant);
        Assert.True(context.Entry(grant).IsHardDeleted);
        context.HardDeletes.Clear();

        context.Restores.Mark(grant);
        Assert.True(context.Entry(grant).IsRestored);

        await context.HardDeleteByKeyAsync<Grant>([Guid.NewGuid()]);
        await context.RestoreByKeyAsync<Grant>([Guid.NewGuid()]);
        Assert.True(context.Entry(grant).IsRestored);
    }

    [Fact]
    public void CoreValueConvertersRoundTripProviderValues()
    {
        var moment = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var date = new DateTimeOffsetConverter();
        Assert.Equal(moment.UtcTicks, date.ConvertToProvider(moment));

        var reason = new ReasonConverter();
        Assert.Equal("spam", reason.ConvertToProvider(new Reason("spam")));

        var cron = new CronExpressionConverter();
        var expression = CronExpressionConverter.FromText("* * * * *");
        Assert.Equal("* * * * *", cron.ConvertToProvider(expression));
        var cronRoundTrip = Assert.IsType<CronExpression>(cron.ConvertFromProvider("* * * * *"));
        Assert.Equal("* * * * *", cronRoundTrip.Text);

        var parameters = new ScheduleParameters(new Dictionary<string, string> { ["key"] = "value" });
        var parameterConverter = new ScheduleParametersConverter();
        var parameterJson = (string)parameterConverter.ConvertToProvider(parameters)!;
        Assert.Equal("value",
            Assert.IsType<ScheduleParameters>(parameterConverter.ConvertFromProvider(parameterJson)).Values["key"]);

        var participants = new ScheduleParticipants([
            new ScheduleParticipant(ScheduleParticipantKind.Email, "test@example.com")
        ]);
        var participantConverter = new ScheduleParticipantsConverter();
        var participantJson = (string)participantConverter.ConvertToProvider(participants)!;
        Assert.Equal("test@example.com",
            Assert.IsType<ScheduleParticipants>(participantConverter.ConvertFromProvider(participantJson)).Items[0].Value);
    }
}
