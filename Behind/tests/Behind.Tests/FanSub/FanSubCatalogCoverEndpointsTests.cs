using System.Text.Json;
using Behind.Common.Configuration;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Domain;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Tests.Helpers;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubCatalogCoverEndpointsTests
{
    [Fact]
    public async Task PropertyCoverUploadRejectsInvalidOwnerVersionAndImage()
    {
        var id = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var commands = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        var context = Substitute.For<IFanSubContext>();
        var files = Substitute.For<IModuleFiles>();
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = 10, MaxDecodedPagePixels = 100 });
        var http = new DefaultHttpContext();
        Assert.IsType<BadRequest>(await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
            id, http, 0, "x.png", queries, commands, context, files, config));
        queries.FindIntellectualProperty(id, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
            id, http, 1, "x.png", queries, commands, context, files, config));
        queries.FindIntellectualProperty(id, http.RequestAborted)
            .Returns(Some(new IntellectualPropertyListing(id, 2, "Property", "", null, false)));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
            id, http, 1, "x.png", queries, commands, context, files, config));
        http.Request.ContentLength = 11;
        Assert.Equal(413, Assert.IsType<JsonHttpResult<CatalogCoverImageLimitResponse>>(
            await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
                id, http, 2, "x.png", queries, commands, context, files, config)).StatusCode);
        http.Request.ContentLength = null;
        http.Request.Body = new MemoryStream(new byte[11]);
        Assert.Equal(413, Assert.IsType<JsonHttpResult<CatalogCoverImageLimitResponse>>(
            await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
                id, http, 2, "x.png", queries, commands, context, files, config)).StatusCode);
        http.Request.Body = new MemoryStream();
        Assert.IsType<BadRequest>(await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
            id, http, 2, "x.png", queries, commands, context, files, config));
        http.Request.Body = new MemoryStream([1, 2, 3]);
        Assert.Equal(415, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
                id, http, 2, "x.png", queries, commands, context, files, config)).StatusCode);
        await files.DidNotReceiveWithAnyArgs().Add(default!, default);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PropertyCoverUploadRespectsRequestBodySizeFeature(bool readOnly)
    {
        var id = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(id, 1, "Property", "", null, false)));
        var feature = Substitute.For<IHttpMaxRequestBodySizeFeature>();
        feature.IsReadOnly.Returns(readOnly);
        var http = RequestWith([1, 2, 3]);
        http.Features.Set(feature);
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = 10 });
        var files = Substitute.For<IModuleFiles>();

        var result = await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
            id, http, 1, "x.png", queries, Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>(),
            Substitute.For<IFanSubContext>(), files, options);

        Assert.Equal(415, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        if (readOnly)
        {
            feature.DidNotReceive().MaxRequestBodySize = Arg.Any<long?>();
        }
        else
        {
            Assert.Equal(10, feature.MaxRequestBodySize);
        }
        await files.DidNotReceiveWithAnyArgs().Add(default!, default);
    }

    [Fact]
    public async Task WorkGroupAndUnitUploadsRejectInvalidRequestsBeforeStorage()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var files = Substitute.For<IModuleFiles>();
        var context = Substitute.For<IFanSubContext>();
        var workCommands = Substitute.For<IVersionedCommands<WorkDraft>>();
        var groupCommands = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        var unitCommands = Substitute.For<IVersionedCommands<WorkUnitDraft>>();
        var content = TestImages.Png(4, 4);

        async Task<IResult> Work(long version, byte[] body) =>
            await FanSubCatalogCoverEndpoints.UploadWorkCoverImage(
                propertyId, workId, RequestWith(body), version, null, queries, workCommands, context, files, Configuration());
        async Task<IResult> Group(long version, byte[] body) =>
            await FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage(
                workId, groupId, RequestWith(body), version, null, queries, groupCommands, context, files, Configuration());
        async Task<IResult> Unit(long version, byte[] body) =>
            await FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage(
                workId, unitId, RequestWith(body), version, null, queries, unitCommands, context, files, Configuration());

        Assert.IsType<BadRequest>(await Work(0, content));
        Assert.IsType<BadRequest>(await Group(0, content));
        Assert.IsType<BadRequest>(await Unit(0, content));
        Assert.IsType<NotFound>(await Work(1, content));
        Assert.IsType<NotFound>(await Group(1, content));
        Assert.IsType<NotFound>(await Unit(1, content));

        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkListing(workId, 1, propertyId, "Property", "Work", "", WorkKind.Manga, false)));
        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkGroupListing(groupId, 1, workId, WorkKind.Manga, "Volume", 1, 12)));
        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkUnitListing(unitId, 1, workId, "Work", "Chapter", 1, false)));
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Work(2, content)).StatusCode);
        Assert.Equal(415, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Work(1, [1, 2, 3])).StatusCode);
        Assert.Equal(415, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Group(1, [1, 2, 3])).StatusCode);
        Assert.Equal(415, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Unit(1, [1, 2, 3])).StatusCode);
        await files.DidNotReceiveWithAnyArgs().Add(default!, default);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GroupAndUnitUploadsRecheckVersionBeforeStoring(bool group)
    {
        var testContext = await CreateContext();
        await using var connection = testContext.Connection;
        await using var database = testContext.Database;
        var workId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var reads = 0;
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWorkGroup(itemId, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Some(new WorkGroupListing(
                itemId, ++reads == 1 ? 1 : 2, workId, WorkKind.Manga, "Volume", 1, 12))));
        queries.FindWorkUnit(itemId, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Some(new WorkUnitListing(
                itemId, ++reads == 1 ? 1 : 2, workId, "Work", "Chapter", 1, false))));
        var files = Substitute.For<IModuleFiles>();
        var request = RequestWith(TestImages.Png(4, 4));

        var result = group
            ? await FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage(
                workId, itemId, request, 1, null, queries,
                Substitute.For<IVersionedCommands<WorkGroupDraft>>(), testContext.Module, files, Configuration())
            : await FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage(
                workId, itemId, request, 1, null, queries,
                Substitute.For<IVersionedCommands<WorkUnitDraft>>(), testContext.Module, files, Configuration());

        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(2, reads);
        Assert.Null(database.Database.CurrentTransaction);
        await files.DidNotReceiveWithAnyArgs().Add(default!, default);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PropertyAndWorkUploadsRejectVersionsChangedDuringUpload(bool property)
    {
        var testContext = await CreateContext();
        await using var connection = testContext.Connection;
        await using var database = testContext.Database;
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var reads = 0;
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(propertyId, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Some(new IntellectualPropertyListing(
                propertyId, ++reads == 1 ? 1 : 2, "Property", "", null, false))));
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Some(new WorkListing(
                workId, ++reads == 1 ? 1 : 2, propertyId, "Property", "Work", "", WorkKind.Manga, false))));
        var files = Substitute.For<IModuleFiles>();
        var request = RequestWith(TestImages.Png(4, 4));
        var result = property
            ? await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
                propertyId, request, 1, null, queries, Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>(),
                testContext.Module, files, Configuration())
            : await FanSubCatalogCoverEndpoints.UploadWorkCoverImage(
                propertyId, workId, request, 1, null, queries, Substitute.For<IVersionedCommands<WorkDraft>>(),
                testContext.Module, files, Configuration());
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(2, reads);
        Assert.Null(database.Database.CurrentTransaction);
        await files.DidNotReceiveWithAnyArgs().Add(default!, default);
    }

    [Theory]
    [InlineData("property")]
    [InlineData("work")]
    [InlineData("group")]
    [InlineData("unit")]
    public async Task SqliteCoverUploadRollsBackStoredMetadataWhenOwnerUpdateConflicts(string ownerType)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var database = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options,
            WebToolsModules.Catalog);
        await database.Database.EnsureCreatedAsync();
        await VerifyCoverUploadConflictRollback(database, ownerType);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresCoverUploadsRollBackStoredMetadataWhenOwnerUpdatesConflict()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "fansub-cover-rollback").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using (var setup = new WebContextPostgres(options, WebToolsModules.Catalog))
        {
            await setup.Database.EnsureCreatedAsync();
        }
        foreach (var ownerType in new[] { "property", "work", "group", "unit" })
        {
            await using var database = new WebContextPostgres(options, WebToolsModules.Catalog);
            await VerifyCoverUploadConflictRollback(database, ownerType);
        }
    }

    private static async Task VerifyCoverUploadConflictRollback(AbstractCoreContext database, string ownerType)
    {
        var module = Assert.IsAssignableFrom<IFanSubContext>(database);
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var ownerId = ownerType switch
        {
            "property" => propertyId,
            "work" => workId,
            "group" => groupId,
            "unit" => unitId,
            _ => throw new InvalidOperationException()
        };
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(propertyId, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(propertyId, 1, "Property", "", null, false)));
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkListing(workId, 1, propertyId, "Property", "Work", "", WorkKind.Manga, false)));
        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkGroupListing(groupId, 1, workId, WorkKind.Manga, "Volume", 1, 12)));
        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkUnitListing(unitId, 1, workId, "Work", "Chapter", 1, false)));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                var upload = call.Arg<IModuleFiles.Upload>();
                var file = new VfsFile(upload.Type, upload.FileName, upload.ContentType, upload.Content.Length);
                database.AddVfsFile(file, Some(ownerId));
                database.Entry(file).StampVersionedKey(imageId, 1);
                await database.SaveChangesAsync(call.Arg<CancellationToken>());
                Assert.True(await database.Set<VfsFile>().IgnoreQueryFilters().AsNoTracking()
                    .AnyAsync(row => EF.Property<Guid>(row, VersionedColumns.Key) == imageId));
                return imageId;
            });
        files.GetScoped(Arg.Any<string>(), ownerId, imageId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(imageId, 1, "cover.png", "image/png", 1)));
        var propertyCommands = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        var workCommands = Substitute.For<IVersionedCommands<WorkDraft>>();
        var groupCommands = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        var unitCommands = Substitute.For<IVersionedCommands<WorkUnitDraft>>();
        propertyCommands.Update(propertyId, 1, Arg.Any<IntellectualPropertyDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        workCommands.Update(workId, 1, Arg.Any<WorkDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        groupCommands.Update(groupId, 1, Arg.Any<WorkGroupDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        unitCommands.Update(unitId, 1, Arg.Any<WorkUnitDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var http = RequestWith(TestImages.Png(4, 4));

        var result = ownerType switch
        {
            "property" => await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
                propertyId, http, 1, "cover.png", queries, propertyCommands, module, files, Configuration()),
            "work" => await FanSubCatalogCoverEndpoints.UploadWorkCoverImage(
                propertyId, workId, http, 1, "cover.png", queries, workCommands, module, files, Configuration()),
            "group" => await FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage(
                workId, groupId, http, 1, "cover.png", queries, groupCommands, module, files, Configuration()),
            "unit" => await FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage(
                workId, unitId, http, 1, "cover.png", queries, unitCommands, module, files, Configuration()),
            _ => throw new InvalidOperationException()
        };

        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Null(database.Database.CurrentTransaction);
        Assert.False(await database.Set<VfsFile>().IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(file => EF.Property<Guid>(file, VersionedColumns.Key) == imageId));
        await files.Received(1).Attach(Arg.Any<string>(), ownerId,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { imageId })), http.RequestAborted);
    }

    [Fact]
    public async Task CoverRemovalRequiresCurrentOwnerAndCover()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var coverId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var propertyCommands = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        var workCommands = Substitute.For<IVersionedCommands<WorkDraft>>();
        var http = new DefaultHttpContext();
        Assert.IsType<BadRequest>(await FanSubCatalogCoverEndpoints.RemoveIntellectualPropertyCoverImage(
            propertyId, http, 0, queries, propertyCommands));
        queries.FindIntellectualProperty(propertyId, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.RemoveIntellectualPropertyCoverImage(
            propertyId, http, 2, queries, propertyCommands));
        var property = new IntellectualPropertyListing(propertyId, 2, "Property", "", null, false);
        queries.FindIntellectualProperty(propertyId, http.RequestAborted).Returns(Some(property));
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.RemoveIntellectualPropertyCoverImage(
            propertyId, http, 2, queries, propertyCommands));
        queries.FindIntellectualProperty(propertyId, http.RequestAborted).Returns(Some(property with { CoverImageId = coverId }));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubCatalogCoverEndpoints.RemoveIntellectualPropertyCoverImage(
            propertyId, http, 1, queries, propertyCommands));

        Assert.IsType<BadRequest>(await FanSubCatalogCoverEndpoints.RemoveWorkCoverImage(
            propertyId, workId, http, 0, queries, workCommands));
        queries.FindWork(workId, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.RemoveWorkCoverImage(
            propertyId, workId, http, 2, queries, workCommands));
        var work = new WorkListing(workId, 2, Guid.NewGuid(), "Property", "Work", "", WorkKind.Manga, false, coverId);
        queries.FindWork(workId, http.RequestAborted).Returns(Some(work));
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.RemoveWorkCoverImage(
            propertyId, workId, http, 2, queries, workCommands));
        queries.FindWork(workId, http.RequestAborted).Returns(Some(work with { IntellectualPropertyId = propertyId, CoverImageId = null }));
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.RemoveWorkCoverImage(
            propertyId, workId, http, 2, queries, workCommands));
        queries.FindWork(workId, http.RequestAborted).Returns(Some(work with { IntellectualPropertyId = propertyId }));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubCatalogCoverEndpoints.RemoveWorkCoverImage(
            propertyId, workId, http, 1, queries, workCommands));
        await propertyCommands.DidNotReceiveWithAnyArgs().Update(default, default, default!, default);
        await workCommands.DidNotReceiveWithAnyArgs().Update(default, default, default!, default);
    }

    [Fact]
    public async Task GroupAndUnitCoverRemovalRequiresCurrentOwnerImageAndVersion()
    {
        var workId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var groupCommands = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        var unitCommands = Substitute.For<IVersionedCommands<WorkUnitDraft>>();
        var http = new DefaultHttpContext();
        async Task<IResult> Group(long version) => await FanSubCatalogCoverEndpoints.RemoveWorkGroupCoverImage(
            workId, groupId, http, version, queries, groupCommands);
        async Task<IResult> Unit(long version) => await FanSubCatalogCoverEndpoints.RemoveWorkUnitCoverImage(
            workId, unitId, http, version, queries, unitCommands);

        Assert.IsType<BadRequest>(await Group(0));
        Assert.IsType<BadRequest>(await Unit(0));
        Assert.IsType<NotFound>(await Group(1));
        Assert.IsType<NotFound>(await Unit(1));
        var group = new WorkGroupListing(groupId, 2, Guid.NewGuid(), WorkKind.Manga, "Volume", 1, 12, Guid.NewGuid());
        var unit = new WorkUnitListing(unitId, 2, Guid.NewGuid(), "Work", "Chapter", 1, false,
            CoverImageId: Guid.NewGuid());
        queries.FindWorkGroup(groupId, http.RequestAborted).Returns(Some(group));
        queries.FindWorkUnit(unitId, http.RequestAborted).Returns(Some(unit));
        Assert.IsType<NotFound>(await Group(1));
        Assert.IsType<NotFound>(await Unit(1));
        queries.FindWorkGroup(groupId, http.RequestAborted).Returns(Some(group with { WorkId = workId, CoverImageId = null }));
        queries.FindWorkUnit(unitId, http.RequestAborted).Returns(Some(unit with { WorkId = workId, CoverImageId = null }));
        Assert.IsType<NotFound>(await Group(1));
        Assert.IsType<NotFound>(await Unit(1));
        queries.FindWorkGroup(groupId, http.RequestAborted).Returns(Some(group with { WorkId = workId }));
        queries.FindWorkUnit(unitId, http.RequestAborted).Returns(Some(unit with { WorkId = workId }));
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Group(1)).StatusCode);
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Unit(1)).StatusCode);
        await groupCommands.DidNotReceiveWithAnyArgs().Update(default, default, default!, default);
        await unitCommands.DidNotReceiveWithAnyArgs().Update(default, default, default!, default);
    }

    [Fact]
    public async Task PublicPropertyCoverRequiresMatchingOwnerAndUsableScopedImage()
    {
        var id = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var files = Substitute.For<IModuleFiles>();
        var http = new DefaultHttpContext();
        var config = Configuration();
        queries.FindPublicIntellectualProperty(id, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.PublicIntellectualPropertyCoverImage(
            id, imageId, http, queries, files, config));
        var property = new IntellectualPropertyListing(id, 1, "Property", "", null, false, Guid.NewGuid());
        queries.FindPublicIntellectualProperty(id, http.RequestAborted).Returns(Some(property));
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.PublicIntellectualPropertyCoverImage(
            id, imageId, http, queries, files, config));
        queries.FindPublicIntellectualProperty(id, http.RequestAborted).Returns(Some(property with { CoverImageId = imageId }));
        files.OpenScoped(FanSubFileTypes.IntellectualPropertyCovers, id, imageId, Arg.Any<int>(), http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.PublicIntellectualPropertyCoverImage(
            id, imageId, http, queries, files, config));
        files.OpenScoped(FanSubFileTypes.IntellectualPropertyCovers, id, imageId, Arg.Any<int>(), http.RequestAborted)
            .Returns(Some(new IModuleFiles.FileContent("image/png", [1, 2, 3])));
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.PublicIntellectualPropertyCoverImage(
            id, imageId, http, queries, files, config));
        var image = TestImages.Png(4, 4);
        files.OpenScoped(FanSubFileTypes.IntellectualPropertyCovers, id, imageId, Arg.Any<int>(), http.RequestAborted)
            .Returns(Some(new IModuleFiles.FileContent("image/png", image)));
        var result = Assert.IsType<FileContentHttpResult>(
            await FanSubCatalogCoverEndpoints.PublicIntellectualPropertyCoverImage(id, imageId, http, queries, files, config));
        Assert.Equal(image, result.FileContents.ToArray());
        Assert.Equal(ImageResponseExtensions.ImmutableCache, http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task IntellectualPropertyCoverUploadStoresValidatedImageAndPreservesHeaderImage()
    {
        var testContext = await CreateContext();
        await using var connection = testContext.Connection;
        await using var database = testContext.Database;
        var context = testContext.Module;
        var id = Guid.NewGuid();
        var headerImageId = Guid.NewGuid();
        var oldCoverId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(
                id, 3, "Example", "Description", headerImageId, false, oldCoverId)));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                return Task.FromResult(imageId);
            });
        files.Attach(
                FanSubFileTypes.IntellectualPropertyCovers,
                id,
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                return Task.CompletedTask;
            });
        files.GetScoped(
                FanSubFileTypes.IntellectualPropertyCovers,
                id,
                imageId,
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                return Task.FromResult(Some(
                    new IModuleFiles.FileMetadata(imageId, 1, "cover.png", "image/png", content.Length)));
            });
        var commands = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        commands.Update(id, 3, Arg.Any<IntellectualPropertyDraft>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                return Task.FromResult<VersionedSaveResult>(
                    new VersionedSaveResult.Saved(new VersionedKey<Guid>(id, 4)));
            });
        var httpContext = RequestWith(content);

        var result = Assert.IsType<Created<CatalogCoverImageUploadResponse>>(
            await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
                id, httpContext, 3, "cover.png", queries, commands, context, files, Configuration()));

        Assert.Equal(201, result.StatusCode);
        Assert.Equal($"/fansub/manage/intellectual-properties/{id}/cover-images/{imageId}", result.Location);
        Assert.Equal(id, result.Value!.Id);
        Assert.Equal(4L, result.Value.Version);
        Assert.Equal(imageId, result.Value.ImageId);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-covers-api-1.0.0",
            JsonSerializer.SerializeToNode(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await files.Received(1).Add(
            Arg.Is<IModuleFiles.Upload>(upload =>
                upload.Type == FanSubFileTypes.IntellectualPropertyCovers
                && upload.FileName == "cover.png"
                && upload.ContentType == "image/png"
                && upload.Content.SequenceEqual(content)),
            httpContext.RequestAborted);
        await files.Received(1).Attach(
            FanSubFileTypes.IntellectualPropertyCovers,
            id,
            Arg.Is<IReadOnlyCollection<Guid>>(keys => keys.SequenceEqual(new[] { imageId })),
            httpContext.RequestAborted);
        await commands.Received(1).Update(
            id,
            3,
            Arg.Is<IntellectualPropertyDraft>(draft =>
                draft.Name == "Example"
                && draft.Description == "Description"
                && draft.HeaderImageId == Some(headerImageId)
                && draft.CoverImageId == Some(imageId)),
            httpContext.RequestAborted);
    }

    [Fact]
    public async Task CatalogCoverUploadsRecheckOwnersInsideSerializableTransactions()
    {
        var testContext = await CreateContext();
        await using var connection = testContext.Connection;
        await using var database = testContext.Database;
        var context = testContext.Module;
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var property = new IntellectualPropertyListing(propertyId, 3, "Property", "", null, false);
        var propertyReads = 0;
        queries.FindIntellectualProperty(propertyId, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                propertyReads++;
                if (propertyReads > 1)
                {
                    Assert.NotNull(database.Database.CurrentTransaction);
                    Assert.Equal(
                        System.Data.IsolationLevel.Serializable,
                        database.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel);
                }
                return Task.FromResult<Option<IntellectualPropertyListing>>(
                    propertyReads == 1 ? Some(property) : None);
            });
        var work = new WorkListing(
            workId, 5, propertyId, "Property", "Work", "", WorkKind.Manga, false, null,
            WorkStatus.Planned, []);
        var workReads = 0;
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                workReads++;
                if (workReads > 1)
                {
                    Assert.NotNull(database.Database.CurrentTransaction);
                    Assert.Equal(
                        System.Data.IsolationLevel.Serializable,
                        database.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel);
                }
                return Task.FromResult<Option<WorkListing>>(workReads == 1 ? Some(work) : None);
            });
        var files = Substitute.For<IModuleFiles>();
        var propertyCommands = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        var workCommands = Substitute.For<IVersionedCommands<WorkDraft>>();

        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage(
            propertyId,
            RequestWith(content),
            3,
            "cover.png",
            queries,
            propertyCommands,
            context,
            files,
            Configuration()));
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.UploadWorkCoverImage(
            propertyId,
            workId,
            RequestWith(content),
            5,
            "cover.png",
            queries,
            workCommands,
            context,
            files,
            Configuration()));

        Assert.Equal(2, propertyReads);
        Assert.Equal(2, workReads);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
        await propertyCommands.DidNotReceive().Update(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<IntellectualPropertyDraft>(), Arg.Any<CancellationToken>());
        await workCommands.DidNotReceive().Update(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<WorkDraft>(), Arg.Any<CancellationToken>());
        Assert.Null(database.Database.CurrentTransaction);
    }

    [Fact]
    public async Task WorkCoverUploadDoesNotStoreFileWhenOwnerIsDeletedDuringBodyRead()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var database = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options,
            WebToolsModules.Catalog);
        await database.Database.EnsureCreatedAsync();
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Example", "Description");
        database.IntellectualProperties.Add(property);
        database.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Manga", "Description", WorkKind.Manga);
        database.Works.Add(work);
        database.Entry(work).StampVersionedKey(workId, 1);
        database.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        await database.SaveChangesAsync();

        var files = Substitute.For<IModuleFiles>();
        var commands = new WorkCommands(database, files);
        var catalogQueries = new FanSubCatalogQueries(database);
        var lookupCount = 0;
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                lookupCount++;
                if (lookupCount == 2)
                {
                    Assert.NotNull(database.Database.CurrentTransaction);
                    Assert.Equal(
                        System.Data.IsolationLevel.Serializable,
                        database.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel);
                }

                return catalogQueries.FindWork(workId, call.Arg<CancellationToken>());
            });

        var content = TestImages.Png(16, 16);
        var body = new PausingReadStream(content);
        var httpContext = RequestWith(content);
        httpContext.Request.Body = body;
        var upload = FanSubCatalogCoverEndpoints.UploadWorkCoverImage(
            propertyId,
            workId,
            httpContext,
            1,
            "cover.png",
            queries,
            commands,
            database,
            files,
            Configuration());

        var deleted = false;
        try
        {
            await body.ReadStarted.WaitAsync(TimeSpan.FromSeconds(5));
            deleted = await commands.Delete(workId);
        }
        finally
        {
            body.ContinueReading();
        }

        var result = await upload;
        Assert.True(deleted);
        Assert.IsType<NotFound>(result);
        Assert.Equal(2, lookupCount);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
        Assert.Null(database.Database.CurrentTransaction);
    }

    [Fact]
    public async Task GroupAndUnitCoverUploadsCheckOwnersInsideSerializableTransactions()
    {
        var testContext = await CreateContext();
        await using var connection = testContext.Connection;
        await using var database = testContext.Database;
        var context = testContext.Module;
        var workId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var group = new WorkGroupListing(groupId, 1, workId, WorkKind.Manga, "Volume", 1, 12);
        var unit = new WorkUnitListing(unitId, 1, workId, "Work", "Chapter", 1, false,
            null, null, false, null);
        var content = TestImages.Png(16, 16);
        var groupRequest = RequestWith(content);
        var unitRequest = RequestWith(content);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var groupReads = 0;
        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                groupReads++;
                if (groupReads == 1)
                {
                    Assert.Null(database.Database.CurrentTransaction);
                }
                else
                {
                    AssertSerializableTransaction(database);
                    Assert.Equal(content.Length, groupRequest.Request.Body.Position);
                }
                return Task.FromResult(groupReads == 1 ? Some(group) : None);
            });
        var unitReads = 0;
        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                unitReads++;
                if (unitReads == 1)
                {
                    Assert.Null(database.Database.CurrentTransaction);
                }
                else
                {
                    AssertSerializableTransaction(database);
                    Assert.Equal(content.Length, unitRequest.Request.Body.Position);
                }
                return Task.FromResult(unitReads == 1 ? Some(unit) : None);
            });
        var files = Substitute.For<IModuleFiles>();
        var groupCommands = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        var unitCommands = Substitute.For<IVersionedCommands<WorkUnitDraft>>();

        var groupResult = await FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage(
            workId, groupId, groupRequest, 1, "cover.png",
            queries, groupCommands, context, files, Configuration());
        var unitResult = await FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage(
            workId, unitId, unitRequest, 1, "cover.png",
            queries, unitCommands, context, files, Configuration());

        Assert.IsType<NotFound>(groupResult);
        Assert.IsType<NotFound>(unitResult);
        Assert.Equal(2, groupReads);
        Assert.Equal(2, unitReads);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
        await groupCommands.DidNotReceive().Update(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<WorkGroupDraft>(), Arg.Any<CancellationToken>());
        await unitCommands.DidNotReceive().Update(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<WorkUnitDraft>(), Arg.Any<CancellationToken>());
        Assert.Null(database.Database.CurrentTransaction);
    }

    [Fact]
    public async Task GroupAndUnitCoverUploadsRejectFilesUnavailableInOwnerScope()
    {
        var testContext = await CreateContext();
        await using var connection = testContext.Connection;
        await using var database = testContext.Database;
        var workId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var groupImageId = Guid.NewGuid();
        var unitImageId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkGroupListing(groupId, 1, workId, WorkKind.Manga, "Volume", 1, 12)));
        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkUnitListing(unitId, 1, workId, "Work", "Chapter", 1, false,
                null, null, false, null)));
        var files = Substitute.For<IModuleFiles>();
        var imageIds = new Queue<Guid>([groupImageId, unitImageId]);
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(imageIds.Dequeue()));
        files.Attach(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        files.GetScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<IModuleFiles.FileMetadata>>(None));
        var groupCommands = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        var unitCommands = Substitute.For<IVersionedCommands<WorkUnitDraft>>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage(
                workId, groupId, RequestWith(content), 1, "cover.png",
                queries, groupCommands, testContext.Module, files, Configuration()));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage(
                workId, unitId, RequestWith(content), 1, "cover.png",
                queries, unitCommands, testContext.Module, files, Configuration()));

        await files.Received(1).GetScoped(
            FanSubFileTypes.WorkGroupCovers, groupId, groupImageId, Arg.Any<CancellationToken>());
        await files.Received(1).GetScoped(
            FanSubFileTypes.WorkUnitCovers, unitId, unitImageId, Arg.Any<CancellationToken>());
        await groupCommands.DidNotReceive().Update(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<WorkGroupDraft>(), Arg.Any<CancellationToken>());
        await unitCommands.DidNotReceive().Update(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<WorkUnitDraft>(), Arg.Any<CancellationToken>());
        Assert.Null(database.Database.CurrentTransaction);
    }

    [Fact]
    public async Task WorkCoverUploadChecksRouteOwnerAndVersionsTheCover()
    {
        var testContext = await CreateContext();
        await using var connection = testContext.Connection;
        await using var database = testContext.Database;
        var context = testContext.Module;
        var propertyId = Guid.NewGuid();
        var otherPropertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var oldCoverId = Guid.NewGuid();
        var progress = new WorkTranslationProgress("ja", Some(2), Some(300), None, None);
        var content = TestImages.Png(16, 16);
        var listing = new WorkListing(
            workId, 5, propertyId, "Example", "Manga", "Description", WorkKind.Manga, false, oldCoverId,
            WorkStatus.Planned, [progress]);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWork(workId, Arg.Any<CancellationToken>()).Returns(Some(listing));
        var files = Substitute.For<IModuleFiles>();
        var commands = Substitute.For<IVersionedCommands<WorkDraft>>();

        var wrongOwner = await FanSubCatalogCoverEndpoints.UploadWorkCoverImage(
            otherPropertyId,
            workId,
            RequestWith(content),
            5,
            "cover.png",
            queries,
            commands,
            context,
            files,
            Configuration());
        Assert.IsType<NotFound>(wrongOwner);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
        await commands.DidNotReceive().Update(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<WorkDraft>(), Arg.Any<CancellationToken>());

        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(imageId);
        files.GetScoped(
                FanSubFileTypes.WorkCovers,
                workId,
                imageId,
                Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(imageId, 1, "cover.png", "image/png", content.Length)));
        commands.Update(workId, 5, Arg.Any<WorkDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(workId, 6)));

        var result = await FanSubCatalogCoverEndpoints.UploadWorkCoverImage(
            propertyId,
            workId,
            RequestWith(content),
            5,
            "cover.png",
            queries,
            commands,
            context,
            files,
            Configuration());

        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).Update(
            workId,
            5,
            Arg.Is<WorkDraft>(draft =>
                draft.Name == "Manga"
                && draft.Description == "Description"
                && draft.Kind == WorkKind.Manga
                && draft.IntellectualPropertyId == propertyId
                && draft.CoverImageId == Some(imageId)
                && draft.Status == WorkStatus.Planned
                && draft.TranslationProgress.SequenceEqual(new[] { progress })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CoverRemovalPreservesOtherCatalogFields()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var headerImageId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(propertyId, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(
                propertyId, 3, "Example", "Description", headerImageId, false, Guid.NewGuid())));
        var propertyCommands = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        propertyCommands.Update(propertyId, 3, Arg.Any<IntellectualPropertyDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(propertyId, 4)));

        var propertyResult = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(
            await FanSubCatalogCoverEndpoints.RemoveIntellectualPropertyCoverImage(
                propertyId, new DefaultHttpContext(), 3, queries, propertyCommands));
        Assert.True(JsonSchemas.IsValid("fansub-catalog-covers-api-1.0.0",
            JsonSerializer.SerializeToNode(propertyResult.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await propertyCommands.Received(1).Update(
            propertyId,
            3,
            Arg.Is<IntellectualPropertyDraft>(draft =>
                draft.Name == "Example"
                && draft.HeaderImageId == Some(headerImageId)
                && draft.CoverImageId.IsNone()),
            Arg.Any<CancellationToken>());

        queries.FindIntellectualProperty(propertyId, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(
                propertyId, 3, "Example", "Description", null, false, Guid.NewGuid())));
        Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(
            await FanSubCatalogCoverEndpoints.RemoveIntellectualPropertyCoverImage(
                propertyId, new DefaultHttpContext(), 3, queries, propertyCommands));
        await propertyCommands.Received(1).Update(
            propertyId, 3,
            Arg.Is<IntellectualPropertyDraft>(draft => draft.HeaderImageId.IsNone() && draft.CoverImageId.IsNone()),
            Arg.Any<CancellationToken>());

        var progress = new WorkTranslationProgress("es", Some(2), Some(20), None, None);
        var work = new WorkListing(
            workId, 8, propertyId, "Example", "Work", "Description", WorkKind.AnimeSeries, false, Guid.NewGuid(),
            WorkStatus.Rejected, [progress]);
        queries.FindWork(workId, Arg.Any<CancellationToken>()).Returns(Some(work));
        var workCommands = Substitute.For<IVersionedCommands<WorkDraft>>();
        workCommands.Update(workId, 8, Arg.Any<WorkDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(workId, 9)));

        var workResult = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(
            await FanSubCatalogCoverEndpoints.RemoveWorkCoverImage(
                propertyId, workId, new DefaultHttpContext(), 8, queries, workCommands));
        Assert.True(JsonSchemas.IsValid("fansub-catalog-covers-api-1.0.0",
            JsonSerializer.SerializeToNode(workResult.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await workCommands.Received(1).Update(
            workId,
            8,
            Arg.Is<WorkDraft>(draft =>
                draft.Name == "Work"
                && draft.IntellectualPropertyId == propertyId
                && draft.CoverImageId.IsNone()
                && draft.Status == WorkStatus.Rejected
                && draft.TranslationProgress.SequenceEqual(new[] { progress })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PublicWorkCoverIsUnavailableWhenItsParentIsNotPublic()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkListing(
                workId, 2, propertyId, "Hidden", "Work", "", WorkKind.Manga, false, imageId)));
        queries.FindPublicIntellectualProperty(propertyId, Arg.Any<CancellationToken>())
            .Returns(None);
        var files = Substitute.For<IModuleFiles>();

        var result = await FanSubCatalogCoverEndpoints.PublicWorkCoverImage(
            propertyId, workId, imageId, new DefaultHttpContext(), queries, files, Configuration());

        Assert.IsType<NotFound>(result);
        await files.DidNotReceive().OpenScoped(
            FanSubFileTypes.WorkCovers,
            workId,
            imageId,
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WorkCoverServingRequiresMatchingOwnerAndValidScopedImage()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var http = new DefaultHttpContext();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var files = Substitute.For<IModuleFiles>();
        var config = Configuration();
        async Task<IResult> Public(Guid property, Guid image) =>
            await FanSubCatalogCoverEndpoints.PublicWorkCoverImage(property, workId, image, http, queries, files, config);
        async Task<IResult> Management(Guid property, Guid image) =>
            await FanSubCatalogCoverEndpoints.ManagementWorkCoverImage(property, workId, image, http, queries, files, config);

        Assert.IsType<NotFound>(await Public(propertyId, imageId));
        Assert.IsType<NotFound>(await Management(propertyId, imageId));
        var work = new WorkListing(workId, 1, propertyId, "Property", "Work", "", WorkKind.Manga, false, imageId);
        queries.FindWork(workId, http.RequestAborted).Returns(Some(work));
        queries.FindPublicIntellectualProperty(propertyId, http.RequestAborted)
            .Returns(Some(new IntellectualPropertyListing(propertyId, 1, "Property", "", null, false)));
        Assert.IsType<NotFound>(await Public(Guid.NewGuid(), imageId));
        Assert.IsType<NotFound>(await Public(propertyId, Guid.NewGuid()));
        Assert.IsType<NotFound>(await Management(Guid.NewGuid(), imageId));
        Assert.IsType<NotFound>(await Management(propertyId, Guid.NewGuid()));
        await files.DidNotReceiveWithAnyArgs().OpenScoped(default!, default, default, default, default);
        files.OpenScoped(FanSubFileTypes.WorkCovers, workId, imageId, Arg.Any<int>(), http.RequestAborted)
            .Returns(None);
        Assert.IsType<NotFound>(await Management(propertyId, imageId));
        files.OpenScoped(FanSubFileTypes.WorkCovers, workId, imageId, Arg.Any<int>(), http.RequestAborted)
            .Returns(Some(new IModuleFiles.FileContent("image/png", [1, 2, 3])));
        Assert.IsType<NotFound>(await Management(propertyId, imageId));
        var image = TestImages.Png(4, 4);
        files.OpenScoped(FanSubFileTypes.WorkCovers, workId, imageId, Arg.Any<int>(), http.RequestAborted)
            .Returns(Some(new IModuleFiles.FileContent("image/png", image)));
        Assert.Equal(image, Assert.IsType<FileContentHttpResult>(await Management(propertyId, imageId)).FileContents);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        Assert.Equal(image, Assert.IsType<FileContentHttpResult>(await Public(propertyId, imageId)).FileContents);
        Assert.Equal(ImageResponseExtensions.ImmutableCache, http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task GroupCoverUploadAndRemovalPreserveGroupFieldsAndVersion()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new FanSubContextSqlite(new DbContextOptionsBuilder<FanSubContextSqlite>()
            .UseSqlite(connection).Options);
        var context = Substitute.For<IFanSubContext>();
        context.Context.Returns(db);
        var workId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var group = new WorkGroupListing(groupId, 3, workId, WorkKind.Manga, "Volume", 2, 12, imageId);
        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>()).Returns(Some(group));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(imageId);
        files.GetScoped(FanSubFileTypes.WorkGroupCovers, groupId, imageId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(imageId, 1, "cover.png", "image/png", content.Length)));
        var commands = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        commands.Update(groupId, 3, Arg.Any<WorkGroupDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(groupId, 4)));
        var wrongOwner = await FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage(
            Guid.NewGuid(), groupId, RequestWith(content), 3, "cover.png", queries, commands, context, files, Configuration());
        Assert.IsType<NotFound>(wrongOwner);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
        var stale = await FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage(
            workId, groupId, RequestWith(content), 2, "cover.png", queries, commands, context, files, Configuration());
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(stale).StatusCode);
        var created = Assert.IsType<Created<CatalogCoverImageUploadResponse>>(
            await FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage(
                workId, groupId, RequestWith(content), 3, "cover.png", queries, commands, context, files, Configuration()));
        Assert.Equal($"/fansub/manage/works/{workId}/groups/{groupId}/cover-images/{imageId}", created.Location);
        await commands.Received().Update(groupId, 3,
            Arg.Is<WorkGroupDraft>(draft => draft.Name == "Volume" && draft.Position == 2
                && draft.TotalUnits == 12 && draft.CoverImageId == Some(imageId)),
            Arg.Any<CancellationToken>());
        var removed = await FanSubCatalogCoverEndpoints.RemoveWorkGroupCoverImage(
            workId, groupId, new DefaultHttpContext(), 3, queries, commands);
        Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(removed);
        await commands.Received().Update(groupId, 3,
            Arg.Is<WorkGroupDraft>(draft => draft.Name == "Volume" && draft.TotalUnits == 12 && draft.CoverImageId.IsNone()),
            Arg.Any<CancellationToken>());
        await FanSubCatalogEndpoints.UpdateWorkGroup(workId, groupId, new UpdateWorkGroupRequest("Renamed", 2, 3),
            new DefaultHttpContext(), queries, commands);
        await commands.Received().Update(groupId, 3,
            Arg.Is<WorkGroupDraft>(draft => draft.Name == "Renamed" && draft.TotalUnits == 12
                && draft.CoverImageId == Some(imageId)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GroupCoverRequiresCurrentVisibleOwnerChain()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkGroupListing(groupId, 1, workId, WorkKind.Manga, "Volume", 1, 12, imageId)));
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkListing(workId, 1, propertyId, "Property", "Work", "", WorkKind.Manga, false)));
        var files = Substitute.For<IModuleFiles>();
        var result = await FanSubCatalogCoverEndpoints.PublicWorkGroupCoverImage(
            propertyId, workId, groupId, imageId, new DefaultHttpContext(), queries, files, Configuration());
        Assert.IsType<NotFound>(result);
        queries.FindPublicIntellectualProperty(propertyId, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(propertyId, 1, "Property", "", null, false)));
        result = await FanSubCatalogCoverEndpoints.PublicWorkGroupCoverImage(
            propertyId, workId, groupId, Guid.NewGuid(), new DefaultHttpContext(), queries, files, Configuration());
        Assert.IsType<NotFound>(result);
        result = await FanSubCatalogCoverEndpoints.PublicWorkGroupCoverImage(
            Guid.NewGuid(), workId, groupId, imageId, new DefaultHttpContext(), queries, files, Configuration());
        Assert.IsType<NotFound>(result);
        await files.DidNotReceive().OpenScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
        var image = TestImages.Png(16, 16);
        files.OpenScoped(FanSubFileTypes.WorkGroupCovers, groupId, imageId, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("image/png", image)));
        var management = Assert.IsType<FileContentHttpResult>(
            await FanSubCatalogCoverEndpoints.ManagementWorkGroupCoverImage(
                workId, groupId, imageId, new DefaultHttpContext(), queries, files, Configuration()));
        Assert.Equal(image, management.FileContents);
        result = await FanSubCatalogCoverEndpoints.PublicWorkGroupCoverImage(
            propertyId, workId, groupId, imageId, new DefaultHttpContext(), queries, files, Configuration());
        Assert.IsNotType<NotFound>(result);
        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>()).Returns(None);
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.PublicWorkGroupCoverImage(
            propertyId, workId, groupId, imageId, new DefaultHttpContext(), queries, files, Configuration()));
    }

    [Fact]
    public async Task PublicCatalogProjectsCurrentGroupCoverUrl()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var unitImageId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindPublicIntellectualPropertyCatalog(propertyId, Arg.Any<CancellationToken>())
            .Returns(Some(new PublicIntellectualPropertyCatalogListing(
                new IntellectualPropertyListing(propertyId, 1, "Property", "", null, false),
                [], [],
                [new PublicCatalogWorkListing("Work", "", WorkKind.Manga, [], [], [], [
                        new PublicCatalogWorkUnitListing(unitId, "Chapter", 1, [], CoverImageId: unitImageId)
                    ],
                    [new PublicCatalogWorkGroupListing(groupId, "Volume", 1, 12, imageId),
                        new PublicCatalogWorkGroupListing(Guid.NewGuid(), "Volume 2", 2)], Id: workId)])));
        var result = Assert.IsType<JsonHttpResult<PublicIntellectualPropertyResponse>>(
            await FanSubPublicCatalogEndpoints.FindPublicIntellectualProperty(
                propertyId, new DefaultHttpContext(), queries, Substitute.For<IModuleFiles>(), Configuration()));
        var groups = Assert.Single(result.Value!.Works).Groups;
        Assert.Equal($"/fansub/catalog/intellectual-properties/{propertyId}/works/{workId}/groups/{groupId}/cover-images/{imageId}",
            groups[0].CoverImageUrl);
        Assert.Null(groups[1].CoverImageUrl);
        Assert.Equal($"/fansub/catalog/intellectual-properties/{propertyId}/works/{workId}/units/{unitId}/cover-images/{unitImageId}",
            Assert.Single(result.Value.Works[0].Units).CoverImageUrl);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-index-api-1.0.0",
            JsonSerializer.SerializeToNode(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
    }

    [Fact]
    public async Task WorkUnitCoverUploadAndRemovalPreserveGroupingAndFiller()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new FanSubContextSqlite(new DbContextOptionsBuilder<FanSubContextSqlite>()
            .UseSqlite(connection).Options);
        var context = Substitute.For<IFanSubContext>();
        context.Context.Returns(db);
        var workId = Guid.NewGuid();
        var otherWorkId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var existingCoverId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkUnitListing(
                unitId, 3, workId, "Work", "Episode", 7, false, groupId, "Season", true, existingCoverId)));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(imageId);
        files.GetScoped(FanSubFileTypes.WorkUnitCovers, unitId, imageId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(imageId, 1, "chapter.png", "image/png", content.Length)));
        var commands = Substitute.For<IVersionedCommands<WorkUnitDraft>>();
        commands.Update(unitId, 3, Arg.Any<WorkUnitDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(unitId, 4)));
        var wrongOwner = await FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage(
            otherWorkId, unitId, RequestWith(content), 3, "chapter.png", queries, commands, context, files, Configuration());
        Assert.IsType<NotFound>(wrongOwner);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
        var stale = await FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage(
            workId, unitId, RequestWith(content), 2, "chapter.png", queries, commands, context, files, Configuration());
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(stale).StatusCode);
        var created = Assert.IsType<Created<CatalogCoverImageUploadResponse>>(
            await FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage(
                workId, unitId, RequestWith(content), 3, "chapter.png", queries, commands, context, files, Configuration()));
        Assert.Equal($"/fansub/manage/works/{workId}/units/{unitId}/cover-images/{imageId}", created.Location);
        Assert.Equal(4L, created.Value!.Version);
        await commands.Received().Update(unitId, 3,
            Arg.Is<WorkUnitDraft>(draft =>
                draft.GroupId == Some(Some(groupId))
                && draft.IsFiller == Some(true)
                && draft.CoverImageId == Some(Some(imageId))),
            Arg.Any<CancellationToken>());

        var removed = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(
            await FanSubCatalogCoverEndpoints.RemoveWorkUnitCoverImage(
                workId, unitId, new DefaultHttpContext(), 3, queries, commands));
        Assert.True(JsonSchemas.IsValid("fansub-catalog-covers-api-1.0.0",
            JsonSerializer.SerializeToNode(removed.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await commands.Received().Update(unitId, 3,
            Arg.Is<WorkUnitDraft>(draft =>
                draft.GroupId == Some(Some(groupId))
                && draft.IsFiller == Some(true)
                && draft.CoverImageId == Some<Option<Guid>>(None)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PublicWorkUnitCoverRequiresTheCurrentImageAndVisibleOwnerChain()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkUnitListing(unitId, 2, workId, "Work", "Chapter", 1, false,
                CoverImageId: imageId)));
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkListing(workId, 1, propertyId, "Property", "Work", "", WorkKind.Manga, false)));
        var files = Substitute.For<IModuleFiles>();
        var httpContext = new DefaultHttpContext();
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.PublicWorkUnitCoverImage(
            propertyId, workId, unitId, Guid.NewGuid(), httpContext, queries, files, Configuration()));
        queries.FindPublicIntellectualProperty(propertyId, Arg.Any<CancellationToken>()).Returns(None);
        Assert.IsType<NotFound>(await FanSubCatalogCoverEndpoints.PublicWorkUnitCoverImage(
            propertyId, workId, unitId, imageId, httpContext, queries, files, Configuration()));
        await files.DidNotReceive().OpenScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>());

        queries.FindPublicIntellectualProperty(propertyId, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(propertyId, 1, "Property", "", null, false)));
        var content = TestImages.Png(16, 16);
        files.OpenScoped(FanSubFileTypes.WorkUnitCovers, unitId, imageId, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("image/png", content)));
        var result = Assert.IsType<FileContentHttpResult>(
            await FanSubCatalogCoverEndpoints.PublicWorkUnitCoverImage(
                propertyId, workId, unitId, imageId, httpContext, queries, files, Configuration()));
        Assert.Equal(content, result.FileContents);
    }

    private static DefaultHttpContext RequestWith(byte[] content)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Body = new MemoryStream(content);
        httpContext.Request.ContentLength = content.Length;
        return httpContext;
    }

    private static async Task<(SqliteConnection Connection, FanSubContextSqlite Database, IFanSubContext Module)>
        CreateContext()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var database = new FanSubContextSqlite(
            new DbContextOptionsBuilder<FanSubContextSqlite>().UseSqlite(connection).Options);
        var module = Substitute.For<IFanSubContext>();
        module.Context.Returns(database);
        return (connection, database, module);
    }

    private static IOptionsSnapshot<FanSubConfiguration> Configuration()
    {
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());
        return options;
    }

    private static void AssertSerializableTransaction(FanSubContextSqlite database)
    {
        Assert.NotNull(database.Database.CurrentTransaction);
        Assert.Equal(
            System.Data.IsolationLevel.Serializable,
            database.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel);
    }
}
