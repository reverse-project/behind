using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Contact.Database.Postgres;
using Behind.Contact.WebApi;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Postgres;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Forum.Database.Postgres;
using Behind.Forum.WebApi;
using Behind.Quotes.Database.Postgres;
using Behind.Quotes.WebApi;
using Behind.Sport.Database.Postgres;
using Behind.Sport.WebApi;
using Behind.Tests.Helpers;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubReleasePagePersistenceTests
{
    [Fact]
    public async Task PageLifecycleRejectsStaleObservationsAndMissingFiles()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(FanSubFileTypes.ReleasePages, ids.ReleaseId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        files.DeleteScopedFile(FanSubFileTypes.ReleasePages, ids.ReleaseId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var commands = new ReleasePageCommands(context, files, Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var page = (await DraftPages(context, ids.ReleaseId)).First();
        var order = (await DraftPages(context, ids.ReleaseId)).Select(p => new ReleasePageOrderItem(p.Id, p.Version)).ToArray();
        var queries = new FanSubReleasePageQueries(context);
        Assert.Equal(page.Id, (await queries.FindDraftPage(ids.ReleaseId, 1, page.Id)).ToNullable()!.Id);
        Assert.True((await queries.FindDraftPage(ids.ReleaseId, 1, Guid.NewGuid())).IsNone());
        Assert.True((await queries.FindDraftPage(ids.ReleaseId, 2, page.Id)).IsNone());
        Assert.True((await queries.FindDraftPage(Guid.NewGuid(), 1, page.Id)).IsNone());
        Assert.True((await queries.FindDraftContentLocale(Guid.NewGuid(), 1)).IsNone());
        Assert.False((await queries.FindDraftContentLocale(ids.ReleaseId, 1)).IsNone());

        Assert.Equal(FanSubRejections.InvalidReleasePageOrder, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Reorder(Guid.Empty, 1, order)).Reason);
        Assert.Equal(FanSubRejections.InvalidReleasePageOrder, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Reorder(ids.ReleaseId, 1, [order[0], order[0]])).Reason);
        Assert.Equal(FanSubRejections.InvalidReleasePageOrder, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Reorder(ids.ReleaseId, 1, [order[0], new ReleasePageOrderItem(Guid.NewGuid(), 1)])).Reason);
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.Reorder(Guid.NewGuid(), 1, order));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.Reorder(ids.ReleaseId, 2, order));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Reorder(ids.ReleaseId, 1, order[..1]));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.Reorder(ids.ReleaseId, 1,
            order.Select(item => item with { ExpectedVersion = item.ExpectedVersion + 1 }).ToArray()));
        files.GetScoped(FanSubFileTypes.ReleasePages, ids.ReleaseId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(None);
        Assert.Equal(FanSubRejections.UnknownReleasePageImage, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Reorder(ids.ReleaseId, 1, order)).Reason);
        files.GetScoped(FanSubFileTypes.ReleasePages, ids.ReleaseId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Reorder(ids.ReleaseId, 1, order));
        Assert.Equal(FanSubRejections.InvalidReleasePage, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.DeleteDraftPage(Guid.Empty, 1, page.Id, 1)).Reason);
        Assert.Equal(FanSubRejections.InvalidReleasePage, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.DeleteDraftPage(ids.ReleaseId, 0, page.Id, 1)).Reason);
        Assert.Equal(FanSubRejections.InvalidReleasePage, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.DeleteDraftPage(ids.ReleaseId, 1, Guid.Empty, 1)).Reason);
        Assert.Equal(FanSubRejections.InvalidReleasePage, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.DeleteDraftPage(ids.ReleaseId, 1, page.Id, 0)).Reason);
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.DeleteDraftPageObserved(Guid.NewGuid(), 1, page.Id, 1, 0));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.DeleteDraftPageObserved(ids.ReleaseId, 2, page.Id, 1, 0));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.DeleteDraftPageObserved(ids.ReleaseId, 1, page.Id, 1, 9));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.DeleteDraftPageObserved(ids.ReleaseId, 1, page.Id, page.Version, page.LifecycleToken));
        Assert.True((await queries.FindDraftPage(ids.ReleaseId, 1, page.Id)).IsNone());
        var deleted = Assert.Single((await new FanSubReleasePageQueries(context)
            .ListDraft(ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(FanSubRejections.InvalidReleasePage, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.RestoreDraftPage(Guid.Empty, 1, page.Id)).Reason);
        Assert.Equal(FanSubRejections.InvalidReleasePage, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.RestoreDraftPage(ids.ReleaseId, 0, page.Id)).Reason);
        Assert.Equal(FanSubRejections.InvalidReleasePage, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.RestoreDraftPage(ids.ReleaseId, 1, Guid.Empty)).Reason);
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.RestoreDraftPageObserved(Guid.NewGuid(), 1, page.Id, 1, 0));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.RestoreDraftPageObserved(ids.ReleaseId, 2, page.Id, 1, 0));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.RestoreDraftPageObserved(ids.ReleaseId, 1, page.Id, 2, deleted.LifecycleToken));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.RestoreDraftPageObserved(ids.ReleaseId, 1, page.Id, 1, 0));
        Assert.Equal(HardDeleteResult.Rejected, await commands.HardDeletePageObserved(ids.ReleaseId, 2, page.Id, 1, deleted.LifecycleToken));
        Assert.Equal(HardDeleteResult.Rejected, await commands.HardDeletePageObserved(ids.ReleaseId, 1, page.Id, 2, deleted.LifecycleToken));
        Assert.Equal(HardDeleteResult.Rejected, await commands.HardDeletePageObserved(ids.ReleaseId, 1, page.Id, 1, 0));
        Assert.Equal(HardDeleteResult.NotFound, await commands.HardDeletePage(Guid.Empty, page.Id));
        Assert.Equal(HardDeleteResult.NotFound, await commands.HardDeletePage(ids.ReleaseId, Guid.Empty));
        Assert.Equal(HardDeleteResult.NotFound, await commands.HardDeletePage(Guid.NewGuid(), page.Id));

        files.GetScoped(FanSubFileTypes.ReleasePages, ids.ReleaseId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(None);
        var missing = Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.RestoreDraftPageObserved(ids.ReleaseId, 1, page.Id, page.Version, deleted.LifecycleToken));
        Assert.Equal(FanSubRejections.UnknownReleasePageImage, missing.Reason);
        files.GetScoped(FanSubFileTypes.ReleasePages, ids.ReleaseId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await commands.RestoreDraftPageObserved(ids.ReleaseId, 1, page.Id, page.Version, deleted.LifecycleToken));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.DeleteDraftPage(ids.ReleaseId, 1, page.Id, page.Version));
        var deletedAgain = Assert.Single((await new FanSubReleasePageQueries(context)
            .ListDraft(ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));
        files.DeleteScopedFile(FanSubFileTypes.ReleasePages, ids.ReleaseId, page.ImageId, Arg.Any<CancellationToken>())
            .Returns(false, true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => commands.HardDeletePageObserved(
            ids.ReleaseId, 1, page.Id, page.Version, deletedAgain.LifecycleToken));
        Assert.Single((await new FanSubReleasePageQueries(context)
            .ListDraft(ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDeletePageObserved(
            ids.ReleaseId, 1, page.Id, page.Version, deletedAgain.LifecycleToken));
        Assert.Empty((await new FanSubReleasePageQueries(context)
            .ListDraft(ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));
        await files.Received(2).DeleteScopedFile(FanSubFileTypes.ReleasePages, ids.ReleaseId, page.ImageId, CancellationToken.None);
    }

    [Fact]
    public async Task PageUploadAndImportRejectMissingStaleAndNonemptyReleases()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var files = Substitute.For<IModuleFiles>();
        var commands = new ReleasePageCommands(context, files, Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var image = TestImages.Png(4, 4);
        var teamId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var pages = new[] { new ReleasePageImportFile("new.png", image) };
        async Task<VersionedSaveResult> Import(Guid release, long version, long expanded = 100000) =>
            Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
                release, version, teamId, accountId, pages, 100000, expanded, 10, 10000)).Result;
        async Task<VersionedSaveResult> Upload(Guid release, long version) =>
            Assert.IsType<ReleasePageUploadResult.Failed>(await commands.Upload(
                release, version, teamId, accountId, "new.png", image, 100000, 10000)).Result;

        Assert.Equal(FanSubRejections.ReleasePageTooLarge, Assert.IsType<VersionedSaveResult.Rejected>(
            await Import(ids.ReleaseId, 1, image.Length - 1)).Reason);
        Assert.IsType<VersionedSaveResult.NotFound>(await Import(Guid.NewGuid(), 1));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await Import(ids.ReleaseId, 2));
        Assert.Equal(FanSubRejections.InvalidReleasePageImport,
            Assert.IsType<VersionedSaveResult.Rejected>(await Import(ids.ReleaseId, 1)).Reason);
        Assert.IsType<VersionedSaveResult.NotFound>(await Upload(Guid.NewGuid(), 1));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await Upload(ids.ReleaseId, 2));
        Assert.IsType<VersionedSaveResult.NotFound>(await Upload(ids.ReleaseId, 1));

        var propertyId = await context.IntellectualProperties
            .Select(property => EF.Property<Guid>(property, VersionedColumns.Key)).SingleAsync();
        var videoWorkId = Guid.NewGuid();
        var videoWork = new Work("Video", "", WorkKind.AnimeSeries);
        context.Add(videoWork);
        context.Entry(videoWork).StampVersionedKey(videoWorkId, 1);
        context.Entry(videoWork).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var videoUnitId = Guid.NewGuid();
        var videoUnit = new WorkUnit("Episode", 1);
        context.Add(videoUnit);
        context.Entry(videoUnit).StampVersionedKey(videoUnitId, 1);
        context.Entry(videoUnit).Property<Guid>("WorkId").CurrentValue = videoWorkId;
        var videoReleaseId = Guid.NewGuid();
        var videoRelease = new Release("en-US", ReleaseStatus.Draft, "");
        context.Add(videoRelease);
        context.Entry(videoRelease).StampVersionedKey(videoReleaseId, 1);
        context.Entry(videoRelease).Property<Guid>("WorkUnitId").CurrentValue = videoUnitId;
        await context.SaveChangesAsync();
        Assert.Equal(FanSubRejections.ReleasePagesNotSupported, Assert.IsType<VersionedSaveResult.Rejected>(
            await Import(videoReleaseId, 1)).Reason);
        Assert.Equal(FanSubRejections.ReleasePagesNotSupported, Assert.IsType<VersionedSaveResult.Rejected>(
            await Upload(videoReleaseId, 1)).Reason);
        Assert.Equal(FanSubRejections.ReleasePagesNotSupported, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Reorder(videoReleaseId, 1, [new ReleasePageOrderItem(ids.PageIds[0], 1)])).Reason);
        Assert.Equal(FanSubRejections.ReleasePagesNotSupported, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.DeleteDraftPage(videoReleaseId, 1, ids.PageIds[0], 1)).Reason);
        Assert.Equal(FanSubRejections.ReleasePagesNotSupported, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.RestoreDraftPage(videoReleaseId, 1, ids.PageIds[0])).Reason);
        var existing = await context.Releases.SingleAsync(release =>
            EF.Property<Guid>(release, VersionedColumns.Key) == ids.ReleaseId);
        var published = new Release("en-US", ReleaseStatus.Published, "");
        context.Add(published);
        context.Entry(published).StampVersionedKey(ids.ReleaseId, 2);
        context.Entry(published).Property<Guid>("WorkUnitId").CurrentValue =
            context.Entry(existing).Property<Guid>("WorkUnitId").CurrentValue;
        await context.SaveChangesAsync();
        Assert.Equal(FanSubRejections.ReleaseFrozen, Assert.IsType<VersionedSaveResult.Rejected>(
            await Import(ids.ReleaseId, 2)).Reason);
        Assert.Equal(FanSubRejections.ReleaseFrozen, Assert.IsType<VersionedSaveResult.Rejected>(
            await Upload(ids.ReleaseId, 2)).Reason);
        Assert.Equal(FanSubRejections.ReleaseFrozen, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Reorder(ids.ReleaseId, 2, [new ReleasePageOrderItem(ids.PageIds[0], 1)])).Reason);
        Assert.Equal(FanSubRejections.ReleaseFrozen, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.DeleteDraftPage(ids.ReleaseId, 2, ids.PageIds[0], 1)).Reason);
        Assert.Equal(FanSubRejections.ReleaseFrozen, Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.RestoreDraftPage(ids.ReleaseId, 2, ids.PageIds[0])).Reason);
        await files.DidNotReceiveWithAnyArgs().Add(default!, default);
    }

    [Fact]
    public async Task FailedPageImportAndUploadRollBackPagesAndCleanUploadedImages()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var seeded = await SeedPages(context);
        var unitId = await context.Releases.Where(release =>
                EF.Property<Guid>(release, VersionedColumns.Key) == seeded.ReleaseId)
            .Select(release => EF.Property<Guid>(release, "WorkUnitId")).SingleAsync();
        var workId = await context.WorkUnits.Where(unit => EF.Property<Guid>(unit, VersionedColumns.Key) == unitId)
            .Select(unit => EF.Property<Guid>(unit, "WorkId")).SingleAsync();
        var releaseId = Guid.NewGuid();
        var release = new Release("en-US", ReleaseStatus.Draft, "");
        context.Add(release);
        context.Entry(release).StampVersionedKey(releaseId, 1);
        context.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        var teamId = Guid.NewGuid();
        var team = new FanSubTeam("Import team", "IMPORT", ["Translator"], "");
        context.Add(team);
        context.Entry(team).StampVersionedKey(teamId, 1);
        var membership = new ReleaseTeamMembership();
        context.Add(membership);
        context.Entry(membership).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = releaseId;
        context.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(membership).Property<Guid>("TeamId").CurrentValue = teamId;
        context.Entry(membership).Property<long>("TeamVersion").CurrentValue = 1;
        await context.SaveChangesAsync();

        var accountId = Guid.NewGuid();
        var accounts = Substitute.For<IFanSubTeamMemberAccountLinkQueries>();
        accounts.IsWorkUploaderAccountAllowed(workId, teamId, 1, accountId, Arg.Any<CancellationToken>()).Returns(true);
        var files = Substitute.For<IModuleFiles>();
        var firstImage = Guid.NewGuid();
        var secondImage = Guid.NewGuid();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(firstImage, secondImage);
        files.GetScoped(FanSubFileTypes.ReleasePages, releaseId, firstImage, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(firstImage, 1, "01.png", "image/png", 1)));
        files.GetScoped(FanSubFileTypes.ReleasePages, releaseId, secondImage, Arg.Any<CancellationToken>())
            .Returns(None);
        files.DeleteScopedFile(FanSubFileTypes.ReleasePages, releaseId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var commands = new ReleasePageCommands(context, files, accounts);
        var image = TestImages.Png(4, 4);
        var result = Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
            releaseId, 1, teamId, accountId, [new("01.png", image), new("02.png", image)],
            100000, 200000, 10, 10000));

        Assert.Equal(FanSubRejections.UnknownReleasePageImage,
            Assert.IsType<VersionedSaveResult.Rejected>(result.Result).Reason);
        await files.Received(1).DeleteScopedFile(FanSubFileTypes.ReleasePages, releaseId, firstImage, CancellationToken.None);
        await files.Received(1).DeleteScopedFile(FanSubFileTypes.ReleasePages, releaseId, secondImage, CancellationToken.None);
        await using var verification = new WebContextSqlite(options, WebToolsModules.Catalog);
        Assert.Empty(await verification.ReleasePages.AsNoTracking().Where(page =>
            EF.Property<Guid>(page, "ReleaseId") == releaseId).ToListAsync());
        var uploadImage = Guid.NewGuid();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(uploadImage);
        files.GetScoped(FanSubFileTypes.ReleasePages, releaseId, uploadImage, Arg.Any<CancellationToken>())
            .Returns(None);
        var uploadCommands = new ReleasePageCommands(verification, files, accounts);
        await Assert.ThrowsAsync<InvalidOperationException>(() => uploadCommands.Upload(
            releaseId, 1, teamId, accountId, "upload.png", image, 100000, 10000));
        await files.Received(1).DeleteScopedFile(FanSubFileTypes.ReleasePages, releaseId, uploadImage, CancellationToken.None);
        Assert.Empty(await verification.ReleasePages.AsNoTracking().Where(page =>
            EF.Property<Guid>(page, "ReleaseId") == releaseId).ToListAsync());
    }

    [Fact]
    public async Task HardDeletingPageRetainsImageReferencedByAnotherPage()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var first = (await DraftPages(context, ids.ReleaseId)).First();
        var shared = new ReleasePage(first.ImageId, "shared.png", 2);
        context.Add(shared);
        context.Entry(shared).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(shared).Property<Guid>("ReleaseId").CurrentValue = ids.ReleaseId;
        context.Entry(shared).Property<long>("ReleaseVersion").CurrentValue = 1;
        await context.SaveChangesAsync();
        var files = Substitute.For<IModuleFiles>();
        var commands = new ReleasePageCommands(context, files, Substitute.For<IFanSubTeamMemberAccountLinkQueries>());

        Assert.IsType<VersionedSaveResult.Saved>(await commands.DeleteDraftPage(ids.ReleaseId, 1, first.Id, first.Version));
        var deleted = Assert.Single((await new FanSubReleasePageQueries(context)
            .ListDraft(ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDeletePageObserved(
            ids.ReleaseId, 1, first.Id, first.Version, deleted.LifecycleToken));
        Assert.Contains(await DraftPages(context, ids.ReleaseId), page => page.ImageId == first.ImageId);
        await files.DidNotReceiveWithAnyArgs().DeleteScopedFile(default!, default, default, default);
    }

    [Fact]
    public async Task ReleasePageValidation_CoversInvalidDuplicatePositionAndDuplicateName()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(
                FanSubFileTypes.ReleasePages,
                ids.ReleaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(
                call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        var commands = new ReleasePageCommands(
            context,
            files,
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());

        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Create(
            new ReleasePageDraft(Guid.Empty, 1, Guid.NewGuid(), "page.png", 0)));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Create(
            new ReleasePageDraft(ids.ReleaseId, 1, Guid.NewGuid(), "../page.png", 0)));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Create(
            new ReleasePageDraft(ids.ReleaseId, 1, Guid.NewGuid(), "01.png", 0)));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Create(
            new ReleasePageDraft(ids.ReleaseId, 1, Guid.NewGuid(), "new.png", 0)));
        files.GetScoped(
                FanSubFileTypes.ReleasePages,
                ids.ReleaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(None);
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Create(
            new ReleasePageDraft(ids.ReleaseId, 1, Guid.NewGuid(), "new.png", 2)));

        Assert.IsType<VersionedSaveResult.NotFound>(await commands.RestoreDraftPage(
            ids.ReleaseId,
            1,
            Guid.NewGuid()));

        Assert.IsType<VersionedSaveResult.NotFound>(await commands.DeleteDraftPage(
            ids.ReleaseId,
            1,
            Guid.NewGuid(),
            1));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.DeleteDraftPage(
            ids.ReleaseId,
            1,
            ids.PageIds[0],
            999));
    }

    [Fact]
    public async Task DraftContentLocaleInheritsFromItsIntellectualProperty()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var propertyId = await context.Set<IntellectualProperty>()
            .Select(property => EF.Property<Guid>(property, "Key"))
            .SingleAsync();
        var locales = Assert.IsAssignableFrom<IContentLocaleStore>(context);
        await locales.StageContentLocale(
            nameof(IntellectualProperty),
            propertyId,
            Some("hu-HU"),
            CancellationToken.None);
        await context.SaveChangesAsync();

        Assert.Equal(
            Some<Option<string>>(Some("hu-HU")),
            await new FanSubReleasePageQueries(context).FindDraftContentLocale(ids.ReleaseId, 1));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresDraftContentLocaleInheritsFromItsIntellectualProperty()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "fansub-page-locale").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }
        await using (var contact = new ContactContextPostgres(new DbContextOptionsBuilder<ContactContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(), provider =>
                provider.MigrationsHistoryTable(ContactModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await contact.Database.MigrateAsync();
        }
        await using (var forum = new ForumContextPostgres(new DbContextOptionsBuilder<ForumContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(), provider =>
                provider.MigrationsHistoryTable(ForumModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await forum.Database.MigrateAsync();
        }
        await using (var quotes = new QuotesContextPostgres(new DbContextOptionsBuilder<QuotesContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(), provider =>
                provider.MigrationsHistoryTable(QuotesModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await quotes.Database.MigrateAsync();
        }
        await using (var sport = new SportContextPostgres(new DbContextOptionsBuilder<SportContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(), provider =>
                provider.MigrationsHistoryTable(SportModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await sport.Database.MigrateAsync();
        }
        var moduleOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using (var module = new FanSubContextPostgres(moduleOptions))
        {
            await module.Database.MigrateAsync();
        }
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        var ids = await SeedPages(context);
        var propertyId = await context.Set<IntellectualProperty>()
            .Select(property => EF.Property<Guid>(property, "Key"))
            .SingleAsync();
        var locales = Assert.IsAssignableFrom<IContentLocaleStore>(context);
        await locales.StageContentLocale(
            nameof(IntellectualProperty),
            propertyId,
            Some("hu-HU"),
            CancellationToken.None);
        await context.SaveChangesAsync();

        Assert.Equal(
            Some<Option<string>>(Some("hu-HU")),
            await new FanSubReleasePageQueries(context).FindDraftContentLocale(ids.ReleaseId, 1));
    }

    [Fact]
    public async Task HardDeleteRejectsSubmittedPageVersions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var pageFiles = Substitute.For<IModuleFiles>();
        pageFiles.GetScoped(
                FanSubFileTypes.ReleasePages,
                ids.ReleaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(
                call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        pageFiles.DeleteScopedFile(
                FanSubFileTypes.ReleasePages,
                ids.ReleaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(true);
        var commands = new ReleasePageCommands(
            context,
            pageFiles,
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var queries = new FanSubReleasePageQueries(context);
        var active = Assert.Single(
            (await queries.ListDraft(ids.ReleaseId, 1)).GetOrElse([]),
            page => page.Id == ids.PageIds[0]);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.DeleteDraftPageObserved(
            ids.ReleaseId, 1, active.Id, active.Version, active.LifecycleToken));
        var deleted = Assert.Single((await queries.ListDraft(
            ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));

        var submission = new FanSubReleaseSubmission(Guid.NewGuid(), FanSubReleaseSubmissionStatus.Pending);
        context.Add(submission);
        context.Entry(submission).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(submission).Property<Guid>("ReleaseId").CurrentValue = ids.ReleaseId;
        context.Entry(submission).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(submission).Property<Guid>("SubmitterTeamId").CurrentValue = Guid.NewGuid();
        await context.SaveChangesAsync();

        Assert.Equal(HardDeleteResult.Rejected, await commands.HardDeletePageObserved(
            ids.ReleaseId, 1, deleted.Id, deleted.Version, deleted.LifecycleToken));
        await pageFiles.DidNotReceive().DeleteScopedFile(
            FanSubFileTypes.ReleasePages,
            ids.ReleaseId,
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HardDeleteRejectsPageWhenItsOwnerChainIsHidden()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var pageFiles = Substitute.For<IModuleFiles>();
        pageFiles.GetScoped(
                FanSubFileTypes.ReleasePages,
                ids.ReleaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(
                call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        var commands = new ReleasePageCommands(
            context,
            pageFiles,
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var queries = new FanSubReleasePageQueries(context);
        var active = Assert.Single(
            (await queries.ListDraft(ids.ReleaseId, 1)).GetOrElse([]),
            page => page.Id == ids.PageIds[0]);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.DeleteDraftPageObserved(
            ids.ReleaseId, 1, active.Id, active.Version, active.LifecycleToken));
        var deleted = Assert.Single((await queries.ListDraft(
            ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));

        var propertyId = await context.Set<IntellectualProperty>()
            .Select(property => EF.Property<Guid>(property, "Key"))
            .SingleAsync();
        var ownerCommands = new IntellectualPropertyCommands(context, Substitute.For<IModuleFiles>());
        Assert.Equal(
            Behind.Common.Database.VersionedLifecycleResult.Applied,
            await ownerCommands.DeleteObserved(propertyId, 1, 0));

        Assert.Equal(HardDeleteResult.NotFound, await commands.HardDeletePageObserved(
            ids.ReleaseId, 1, deleted.Id, deleted.Version, deleted.LifecycleToken));
        await pageFiles.DidNotReceive().DeleteScopedFile(
            FanSubFileTypes.ReleasePages,
            ids.ReleaseId,
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SqliteObservedDeleteRacingReorderRejectsStaleDelete()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-release-page-race-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 1,
            Pooling = false
        }.ToString();
        await using var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;

        (Guid ReleaseId, Guid[] PageIds) ids;
        await using (var seed = new WebContextSqlite(options, WebToolsModules.Catalog))
        {
            TestDbContextFactory.InitializeSchema(seed);
            ids = await SeedPages(seed);
        }

        await using var editing = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var deleting = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var editTransaction =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var pages = await DraftPages(editing, ids.ReleaseId);
        Assert.IsType<VersionedSaveResult.Saved>(await Commands(editing, ids.ReleaseId).Reorder(
            ids.ReleaseId,
            1,
            pages.Reverse().Select(page => new ReleasePageOrderItem(page.Id, page.Version)).ToArray()));

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => Commands(deleting, ids.ReleaseId).DeleteDraftPageObserved(
                ids.ReleaseId, 1, ids.PageIds[0], 1, 0));
        var sqliteException = exception as SqliteException ?? exception.InnerException as SqliteException;
        Assert.NotNull(sqliteException);
        Assert.Contains(sqliteException.SqliteErrorCode, new[] { 5, 6 });
        await editTransaction.CommitAsync();

        await using var verify = new WebContextSqlite(options, WebToolsModules.Catalog);
        var current = await DraftPages(verify, ids.ReleaseId);
        var editedPage = Assert.Single(current, page => page.Id == ids.PageIds[0]);
        Assert.Equal(2, editedPage.Version);
        Assert.Equal(1, editedPage.Position);
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await Commands(verify, ids.ReleaseId).DeleteDraftPageObserved(
                ids.ReleaseId, 1, editedPage.Id, 1, 0));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresObservedDeleteRacingReorderRejectsStaleDelete()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "fansub-page-race").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }
        var moduleOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using (var module = new FanSubContextPostgres(moduleOptions))
        {
            await module.Database.MigrateAsync();
        }
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;

        (Guid ReleaseId, Guid[] PageIds) ids;
        await using (var seed = new WebContextPostgres(options, WebToolsModules.Catalog))
        {
            ids = await SeedPages(seed);
        }

        await using var deleting = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var editing = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var deletion =
            await deleting.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(await Commands(deleting, ids.ReleaseId)
            .DeleteDraftPageObserved(ids.ReleaseId, 1, ids.PageIds[0], 1, 0));
        await using var edit =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var pages = await DraftPages(editing, ids.ReleaseId);
        Assert.IsType<VersionedSaveResult.Saved>(await Commands(editing, ids.ReleaseId).Reorder(
            ids.ReleaseId,
            1,
            pages.Reverse().Select(page => new ReleasePageOrderItem(page.Id, page.Version)).ToArray()));
        await edit.CommitAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => deletion.CommitAsync());
        Assert.Equal(PostgresErrorCodes.SerializationFailure, exception.SqlState);

        await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
        var current = await DraftPages(verify, ids.ReleaseId);
        var editedPage = Assert.Single(current, page => page.Id == ids.PageIds[0]);
        Assert.Equal(2, editedPage.Version);
        Assert.Equal(1, editedPage.Position);
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await Commands(verify, ids.ReleaseId).DeleteDraftPageObserved(
                ids.ReleaseId, 1, editedPage.Id, 1, 0));
    }

    private static async Task<(Guid ReleaseId, Guid[] PageIds)> SeedPages(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Page race property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Page race work", "", WorkKind.Manga);
        db.Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Page race unit", 1);
        db.Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var releaseId = Guid.NewGuid();
        var release = new Release("en-US", ReleaseStatus.Draft, "");
        db.Add(release);
        db.Entry(release).StampVersionedKey(releaseId, 1);
        db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;

        var pageIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        for (var position = 0; position < pageIds.Length; position++)
        {
            var page = new ReleasePage(Guid.NewGuid(), $"{position + 1:00}.png", position);
            db.Add(page);
            db.Entry(page).StampVersionedKey(pageIds[position], 1);
            db.Entry(page).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            db.Entry(page).Property<long>("ReleaseVersion").CurrentValue = 1;
        }
        await db.SaveChangesAsync();
        return (releaseId, pageIds);
    }

    private static async Task<IReadOnlyList<ReleasePageListing>> DraftPages(
        IFanSubContext module, Guid releaseId) =>
        (await new FanSubReleasePageQueries(module).ListDraft(releaseId, 1)).GetOrElse([]);

    private static ReleasePageCommands Commands(IFanSubContext module, Guid releaseId)
    {
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(
                FanSubFileTypes.ReleasePages,
                releaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(
                call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        return new ReleasePageCommands(
            module,
            files,
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
    }
}
