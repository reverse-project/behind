using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using NSubstitute;
using System.Text.Json;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubCatalogEndpointsTests
{
    [Fact]
    public async Task CreateWorkValidatesProgressAndDefaultsStatus()
    {
        var owner = Guid.NewGuid();
        var work = Guid.NewGuid();
        var commands = Substitute.For<IVersionedCommands<WorkDraft>>();
        commands.Create(Arg.Any<WorkDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(work, 1)));
        var http = new DefaultHttpContext();
        var invalid = new WorkRequest("Work", "", WorkKind.Manga, TranslationProgress: [null!]);
        Assert.IsType<BadRequest>(await FanSubCatalogEndpoints.CreateWork(owner, invalid, http, commands));
        await commands.DidNotReceiveWithAnyArgs().Create(default!, default);

        await FanSubCatalogEndpoints.CreateWork(owner, new WorkRequest("Work", "", WorkKind.Manga), http, commands);
        await commands.Received(1).Create(
            Arg.Is<WorkDraft>(draft => draft.IntellectualPropertyId == owner && draft.Status == WorkStatus.Active
                && draft.TranslationProgress.IsEmpty), http.RequestAborted);

        var progress = new WorkTranslationProgressRequest("en-US", 2, 10, null, 3);
        await FanSubCatalogEndpoints.CreateWork(owner,
            new WorkRequest("Work", "", WorkKind.Manga, WorkStatus.Planned, [progress]), http, commands);
        await commands.Received(1).Create(
            Arg.Is<WorkDraft>(draft => draft.Status == WorkStatus.Planned && draft.TranslationProgress.Length == 1
                && draft.TranslationProgress[0].Locale == "en-US"
                && draft.TranslationProgress[0].CompletedUnits == Some(2)),
            http.RequestAborted);
    }

    [Fact]
    public async Task AliasManagementPassesSearchBeforePagination()
    {
        var ownerId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListCatalogAliases(CatalogAliasOwnerScope.Work, ownerId, Arg.Any<ListRequest>(),
                DeletionState.Active, Arg.Any<CancellationToken>(), true)
            .Returns(new PagedResult<CatalogAliasListing>(1, 2, 1, 10,
                Some<IEnumerable<CatalogAliasListing>>(
                    [new CatalogAliasListing(Guid.NewGuid(), 2, ownerId, CatalogAliasOwnerScope.Work,
                        "Alias", false, 4)])));
        var context = new DefaultHttpContext();

        var result = Assert.IsType<JsonHttpResult<CatalogAliasesResponse>>(await FanSubCatalogEndpoints.ManageCatalogAliases(
            CatalogAliasOwnerScope.Work, ownerId, context, queries, Substitute.For<IAuthorizationService>(),
            page: 2, search: "  Alias  "));

        await queries.Received(1).ListCatalogAliases(CatalogAliasOwnerScope.Work, ownerId,
            Arg.Is<ListRequest>(request => request.Search == Some("Alias") && request.Flipper.Index == 2),
            DeletionState.Active, context.RequestAborted, true);
        Assert.Equal(4, Assert.Single(result.Value!.Items.Items).LifecycleToken);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
    }

    [Fact]
    public async Task WorkHierarchyManagementPassesSearchBeforePagination()
    {
        var workId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var context = new DefaultHttpContext();
        var authorization = Substitute.For<IAuthorizationService>();
        queries.FindWork(workId, Arg.Any<CancellationToken>()).Returns(Some(new WorkListing(
            workId, 1, Guid.NewGuid(), "IP", "Work", "", WorkKind.AnimeSeries, false)));
        var groupId = Guid.NewGuid();
        queries.ListWorkGroups(workId, Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(),
                None, DeletionState.Active, true)
            .Returns(new PagedResult<WorkGroupListing>(1, 2, 1, 10,
                Some<IEnumerable<WorkGroupListing>>(
                    [new WorkGroupListing(groupId, 2, workId, WorkKind.AnimeSeries, "Season", 1,
                        LifecycleToken: 8)])));
        queries.ListWorkUnits(workId, Arg.Any<ListRequest>(), DeletionState.Active,
                Arg.Any<CancellationToken>(), includeLifecycleTokens: true)
            .Returns(new PagedResult<WorkUnitListing>(0, 2, 0, 10, None));

        var groupList = Assert.IsType<JsonHttpResult<WorkGroupsResponse>>(
            await FanSubCatalogEndpoints.ManageWorkGroups(
                workId, context, queries, authorization, page: 2, search: "  Volume  "));
        await queries.Received(1).ListWorkGroups(workId,
            Arg.Is<ListRequest>(request => request.Search == Some("Volume") && request.Flipper.Index == 2),
            context.RequestAborted, None, DeletionState.Active, true);
        Assert.Equal(8, Assert.Single(groupList.Value!.Items.Items).LifecycleToken);
        queries.ListWorkGroups(workId, Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(),
                Some(true), DeletionState.Active, true)
            .Returns(new PagedResult<WorkGroupListing>(1, 1, 1, 10,
                Some<IEnumerable<WorkGroupListing>>(
                    [new WorkGroupListing(Guid.NewGuid(), 1, workId, WorkKind.AnimeSeries, "Season", 1,
                        HasFiller: true, HasNonFiller: true)])));
        var seasonList = Assert.IsType<JsonHttpResult<WorkGroupsResponse>>(
            await FanSubCatalogEndpoints.ManageWorkGroups(
                workId, context, queries, authorization, isFiller: true));
        var season = Assert.Single(seasonList.Value!.Items.Items);
        Assert.True(season.HasFiller);
        Assert.True(season.HasNonFiller);
        await queries.Received(1).ListWorkGroups(
            workId, Arg.Any<ListRequest>(), context.RequestAborted, Some(true), DeletionState.Active, true);
        await FanSubCatalogEndpoints.ManageWorkUnits(workId, context, queries,
            Substitute.For<IAuthorizationService>(), page: 2, search: "  Chapter  ");
        await queries.Received(1).ListWorkUnits(workId,
            Arg.Is<ListRequest>(request => request.Search == Some("Chapter") && request.Flipper.Index == 2),
            DeletionState.Active, context.RequestAborted, includeLifecycleTokens: true);

        var unitGroupId = Guid.NewGuid();
        queries.ListWorkUnits(workId, Arg.Any<ListRequest>(), DeletionState.Active,
                Arg.Any<CancellationToken>(), Some(unitGroupId), false, includeLifecycleTokens: true)
            .Returns(new PagedResult<WorkUnitListing>(0, 2, 0, 10, None));
        await FanSubCatalogEndpoints.ManageWorkUnits(workId, context, queries,
            Substitute.For<IAuthorizationService>(), page: 2, search: "  Chapter  ", groupId: unitGroupId);
        await queries.Received(1).ListWorkUnits(workId,
            Arg.Is<ListRequest>(request => request.Search == Some("Chapter") && request.Flipper.Index == 2),
            DeletionState.Active, context.RequestAborted, Some(unitGroupId), false, includeLifecycleTokens: true);
        queries.ListWorkUnits(workId, Arg.Any<ListRequest>(), DeletionState.Active,
                Arg.Any<CancellationToken>(), None, true, includeLifecycleTokens: true)
            .Returns(new PagedResult<WorkUnitListing>(0, 1, 0, 10, None));
        await FanSubCatalogEndpoints.ManageWorkUnits(workId, context, queries,
            Substitute.For<IAuthorizationService>(), ungrouped: true);
        await queries.Received(1).ListWorkUnits(workId, Arg.Any<ListRequest>(),
            DeletionState.Active, context.RequestAborted, None, true, includeLifecycleTokens: true);
        queries.ListWorkUnits(workId, Arg.Any<ListRequest>(), DeletionState.Active,
                Arg.Any<CancellationToken>(), Some(unitGroupId), false, Some(false), includeLifecycleTokens: true)
            .Returns(new PagedResult<WorkUnitListing>(0, 2, 0, 10, None));
        await FanSubCatalogEndpoints.ManageWorkUnits(workId, context, queries,
            Substitute.For<IAuthorizationService>(), page: 2, search: "  Episode  ",
            groupId: unitGroupId, isFiller: false);
        await queries.Received(1).ListWorkUnits(workId,
            Arg.Is<ListRequest>(request => request.Search == Some("Episode") && request.Flipper.Index == 2),
            DeletionState.Active, context.RequestAborted, Some(unitGroupId), false, Some(false), includeLifecycleTokens: true);
        Assert.IsType<BadRequest>(await FanSubCatalogEndpoints.ManageWorkUnits(workId, context, queries,
            Substitute.For<IAuthorizationService>(), groupId: groupId, ungrouped: true));
        Assert.IsType<BadRequest>(await FanSubCatalogEndpoints.ManageWorkUnits(workId, context, queries,
            Substitute.For<IAuthorizationService>(), groupId: Guid.Empty));
    }

    [Fact]
    public async Task WorkUnitRequestsForwardOptionalFiller()
    {
        var workId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var context = new DefaultHttpContext();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkUnitListing(unitId, 2, workId, "Work", "Unit", 1, false)));
        var commands = Substitute.For<IVersionedCommands<WorkUnitDraft>>();
        commands.Create(Arg.Any<WorkUnitDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Rejected("test"));
        commands.Update(unitId, 2, Arg.Any<WorkUnitDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Rejected("test"));

        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(new WorkUnitRequest("Episode", 1, true), jsonOptions)));
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(new UpdateWorkUnitRequest("Episode", 1, 2, false), jsonOptions)));
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(new WorkUnitRequest("Episode", 1), jsonOptions)));
        await FanSubCatalogEndpoints.CreateWorkUnit(workId, new WorkUnitRequest("Episode", 1, true), context, commands);
        await commands.Received(1).Create(
            Arg.Is<WorkUnitDraft>(draft => draft.IsFiller == Some(true)), context.RequestAborted);
        await FanSubCatalogEndpoints.UpdateWorkUnit(workId, unitId,
            new UpdateWorkUnitRequest("Episode", 1, 2, false), context, queries, commands);
        await commands.Received(1).Update(unitId, 2,
            Arg.Is<WorkUnitDraft>(draft => draft.IsFiller == Some(false)), context.RequestAborted);
        await FanSubCatalogEndpoints.UpdateWorkUnit(workId, unitId,
            new UpdateWorkUnitRequest("Episode", 1, 2), context, queries, commands);
        await commands.Received(1).Update(unitId, 2,
            Arg.Is<WorkUnitDraft>(draft => draft.IsFiller.IsNone()), context.RequestAborted);

        queries.FindWork(workId, Arg.Any<CancellationToken>()).Returns(Some(new WorkListing(
            workId, 1, Guid.NewGuid(), "IP", "Work", "", WorkKind.AnimeSeries, false)));
        queries.ListWorkUnits(workId, Arg.Any<ListRequest>(), DeletionState.Active,
                Arg.Any<CancellationToken>(), includeLifecycleTokens: true)
            .Returns(new PagedResult<WorkUnitListing>(1, 1, 1, 10,
                Some<IEnumerable<WorkUnitListing>>(
                    [new WorkUnitListing(unitId, 2, workId, "Work", "Unit", 1, false, IsFiller: true)])));
        var list = Assert.IsType<JsonHttpResult<WorkUnitsResponse>>(
            await FanSubCatalogEndpoints.ManageWorkUnits(workId, context, queries, Substitute.For<IAuthorizationService>()));
        Assert.True(Assert.Single(list.Value!.Items.Items).IsFiller);
        Assert.Equal(0, Assert.Single(list.Value.Items.Items).LifecycleToken);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(list.Value, jsonOptions)));
    }

    [Fact]
    public async Task RelationshipManagementForwardsSearchAndKind()
    {
        var workId = Guid.NewGuid();
        var context = new DefaultHttpContext();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(),
                ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());
        var relationship = new WorkRelationshipListing(
            Guid.NewGuid(), 2, workId, "Source", Guid.NewGuid(), "Other", WorkRelationshipKind.Sequel,
            false, 4);
        queries.ListWorkRelationships(workId, Arg.Any<ListRequest>(), DeletionState.Active,
                Arg.Any<CancellationToken>(), Some(WorkRelationshipKind.Sequel), true)
            .Returns(new PagedResult<WorkRelationshipListing>(1, 2, 1, 10,
                Some<IEnumerable<WorkRelationshipListing>>([relationship])));

        Assert.IsType<JsonHttpResult<WorkRelationshipsResponse>>(await FanSubCatalogEndpoints.ManageWorkRelationships(
            workId, context, queries, authorization,
            page: 2, search: "  Other  ", kind: WorkRelationshipKind.Sequel));
        await queries.Received(1).ListWorkRelationships(workId,
            Arg.Is<ListRequest>(request => request.Search == Some("Other") && request.Flipper.Index == 2),
            DeletionState.Active, context.RequestAborted, Some(WorkRelationshipKind.Sequel), true);
        Assert.Equal(4, relationship.LifecycleToken);
        var activeResponse = Assert.IsType<JsonHttpResult<WorkRelationshipsResponse>>(
            await FanSubCatalogEndpoints.ManageWorkRelationships(
                workId, context, queries, authorization, kind: WorkRelationshipKind.Sequel));
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(activeResponse.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));

        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubCatalogEndpoints.ManageWorkRelationships(
                workId, context, queries, authorization, deleted: true)).StatusCode);
        authorization.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(),
                ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Success());
        var deletedRelationship = relationship with { IsDeleted = true, LifecycleToken = 5 };
        queries.ListWorkRelationships(workId, Arg.Any<ListRequest>(), DeletionState.Deleted,
                Arg.Any<CancellationToken>(), Some(WorkRelationshipKind.Sequel), true)
            .Returns(new PagedResult<WorkRelationshipListing>(1, 1, 1, 10,
                Some<IEnumerable<WorkRelationshipListing>>([deletedRelationship])));
        var deletedResponse = Assert.IsType<JsonHttpResult<WorkRelationshipsResponse>>(
            await FanSubCatalogEndpoints.ManageWorkRelationships(
                workId, context, queries, authorization, deleted: true, kind: WorkRelationshipKind.Sequel));
        await queries.Received(1).ListWorkRelationships(workId, Arg.Any<ListRequest>(), DeletionState.Deleted,
            context.RequestAborted, Some(WorkRelationshipKind.Sequel), true);
        Assert.True(Assert.Single(deletedResponse.Value!.Items.Items).IsDeleted);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(deletedResponse.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        Assert.IsType<BadRequest>(await FanSubCatalogEndpoints.ManageWorkRelationships(
            workId, context, queries, Substitute.For<IAuthorizationService>(), kind: (WorkRelationshipKind)999));
    }

    [Fact]
    public async Task WorkGroupManagementChecksOwnersAndPassesObservedVersions()
    {
        var workId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var groups = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        var assignments = Substitute.For<IFanSubWorkUnitGroupingCommands>();
        var context = new DefaultHttpContext();
        var authorization = Substitute.For<IAuthorizationService>();

        Assert.IsType<NotFound>(await FanSubCatalogEndpoints.ManageWorkGroups(
            workId, context, queries, authorization));
        Assert.IsType<NotFound>(await FanSubCatalogEndpoints.UpdateWorkGroup(
            workId, groupId, new("Volume", 1, 3), context, queries, groups));
        Assert.IsType<NotFound>(await FanSubCatalogEndpoints.SetWorkUnitGroup(
            workId, unitId, new(4, groupId), context, queries, assignments));
        await assignments.DidNotReceive().SetGroup(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<Option<Guid>>(), Arg.Any<CancellationToken>());

        queries.FindWork(workId, Arg.Any<CancellationToken>()).Returns(Some(new WorkListing(
            workId, 1, Guid.NewGuid(), "IP", "Manga", "", WorkKind.Manga, false)));
        queries.ListWorkGroups(workId, Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(),
                None, DeletionState.Active, true)
            .Returns(new PagedResult<WorkGroupListing>(1, 1, 1, 10,
                Some<IEnumerable<WorkGroupListing>>(
                    [new WorkGroupListing(groupId, 3, workId, WorkKind.Manga, "Volume", 1)])));
        var list = Assert.IsType<JsonHttpResult<WorkGroupsResponse>>(
            await FanSubCatalogEndpoints.ManageWorkGroups(workId, context, queries, authorization));
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(list.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));

        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkGroupListing(groupId, 3, workId, WorkKind.Manga, "Volume", 1)));
        groups.Update(groupId, 3, Arg.Any<WorkGroupDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        await FanSubCatalogEndpoints.UpdateWorkGroup(
            workId, groupId, new("Renamed", 2, 3), context, queries, groups);
        await groups.Received(1).Update(groupId, 3, new WorkGroupDraft("Renamed", 2, workId), context.RequestAborted);

        queries.FindWorkGroup(groupId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkGroupListing(groupId, 3, workId, WorkKind.Manga, "Volume", 1, 12)));
        await FanSubCatalogEndpoints.UpdateWorkGroup(
            workId, groupId, new("Preserved", 2, 3), context, queries, groups);
        await groups.Received(1).Update(groupId, 3, new WorkGroupDraft("Preserved", 2, workId, 12), context.RequestAborted);
        var clearTotal = JsonSerializer.Deserialize<UpdateWorkGroupRequest>(
            """{"name":"Clear","position":2,"expectedVersion":3,"totalUnits":null}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        await FanSubCatalogEndpoints.UpdateWorkGroup(workId, groupId, clearTotal, context, queries, groups);
        await groups.Received(1).Update(groupId, 3, new WorkGroupDraft("Clear", 2, workId), context.RequestAborted);
        var invalidTotal = JsonSerializer.Deserialize<UpdateWorkGroupRequest>(
            """{"name":"Invalid","position":2,"expectedVersion":3,"totalUnits":-1}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.IsType<BadRequest>(await FanSubCatalogEndpoints.UpdateWorkGroup(
            workId, groupId, invalidTotal, context, queries, groups));

        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkUnitListing(unitId, 4, workId, "Manga", "Chapter", 1, false)));
        assignments.SetGroup(unitId, 4, Some(groupId), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        assignments.SetGroup(unitId, 4, None, Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        await FanSubCatalogEndpoints.SetWorkUnitGroup(workId, unitId, new(4, groupId), context, queries, assignments);
        await FanSubCatalogEndpoints.SetWorkUnitGroup(workId, unitId, new(4, null), context, queries, assignments);
        await assignments.Received(1).SetGroup(unitId, 4, Some(groupId), context.RequestAborted);
        await assignments.Received(1).SetGroup(unitId, 4, None, context.RequestAborted);
        Assert.IsType<NotFound>(await FanSubCatalogEndpoints.SetWorkUnitGroup(
            Guid.NewGuid(), unitId, new(4, null), context, queries, assignments));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("2147483648")]
    [InlineData("\"12\"")]
    [InlineData("true")]
    public async Task WorkGroupCreationRejectsInvalidTotalWithoutCallingCommands(string total)
    {
        var commands = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        var request = JsonSerializer.Deserialize<WorkGroupRequest>(
            $$"""{"name":"Volume","position":1,"totalUnits":{{total}}}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.IsType<BadRequest>(await FanSubCatalogEndpoints.CreateWorkGroup(
            Guid.NewGuid(), request, new DefaultHttpContext(), commands));
        await commands.DidNotReceiveWithAnyArgs().Create(default!, default);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("12", 12)]
    public async Task WorkGroupCreationForwardsValidTotals(string total, int expected)
    {
        var workId = Guid.NewGuid();
        var commands = Substitute.For<IVersionedCommands<WorkGroupDraft>>();
        commands.Create(Arg.Any<WorkGroupDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var request = JsonSerializer.Deserialize<WorkGroupRequest>(
            $$"""{"name":"Volume","position":1,"totalUnits":{{total}}}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        await FanSubCatalogEndpoints.CreateWorkGroup(workId, request, new DefaultHttpContext(), commands);
        await commands.Received(1).Create(new WorkGroupDraft("Volume", 1, workId, expected), default);
    }

    [Fact]
    public void GroupAssignmentRequiresAnExplicitGroupOrNull()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<SetWorkUnitGroupRequest>("""{"expectedVersion":4}""", options));
        var clear = JsonSerializer.Deserialize<SetWorkUnitGroupRequest>(
            """{"expectedVersion":4,"groupId":null}""", options);
        Assert.NotNull(clear);
        Assert.Null(clear.GroupId);
    }

    [Fact]
    public async Task PropertyManagementValidatesAndForwardsTheLetterFilter()
    {
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        queries.ListIntellectualProperties(
                Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), true)
            .Returns(new PagedResult<IntellectualPropertyListing>(0, 1, 0, 10, None));

        var result = await FanSubCatalogEndpoints.ManageIntellectualProperties(
            new DefaultHttpContext(), queries, authorization, letter: " a ");
        Assert.IsType<JsonHttpResult<IntellectualPropertiesResponse>>(result);
        await queries.Received(1).ListIntellectualProperties(
            Arg.Is<ListRequest>(request => request.Letter == Some("A")),
            DeletionState.Active,
            Arg.Any<CancellationToken>(),
            true);

        var invalid = await FanSubCatalogEndpoints.ManageIntellectualProperties(
            new DefaultHttpContext(), queries, authorization, letter: "AB");
        Assert.IsType<BadRequest>(invalid);
        await queries.Received(1).ListIntellectualProperties(
            Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>());
    }

    [Fact]
    public async Task CatalogManagementListsMatchTheLifecycleSnapshotSchema()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListIntellectualProperties(
                Arg.Any<ListRequest>(), DeletionState.Active, Arg.Any<CancellationToken>(), true)
            .Returns(new PagedResult<IntellectualPropertyListing>(1, 1, 1, 10,
                Some<IEnumerable<IntellectualPropertyListing>>(
                    [new IntellectualPropertyListing(propertyId, 2, "Property", "", null, false, null, 3)])));
        queries.ListWorks(
                Arg.Any<ListRequest>(), Some(propertyId), DeletionState.Active, Arg.Any<CancellationToken>(), true)
            .Returns(new PagedResult<WorkListing>(1, 1, 1, 10,
                Some<IEnumerable<WorkListing>>(
                    [new WorkListing(workId, 4, propertyId, "Property", "Work", "", WorkKind.Manga, false,
                        Status: WorkStatus.Active, TranslationProgress: [], LifecycleToken: 5)])));
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.True(JsonSchemas.IsValid(
            "fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(new VersionedLifecycleRequest(2, 3), options)));
        Assert.True(JsonSchemas.IsValid(
            "fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(new VersionedLifecycleSnapshot(2, true, 3), options)));

        var properties = Assert.IsType<JsonHttpResult<IntellectualPropertiesResponse>>(
            await FanSubCatalogEndpoints.ManageIntellectualProperties(
                new DefaultHttpContext(), queries, Substitute.For<IAuthorizationService>()));
        Assert.True(JsonSchemas.IsValid(
            "fansub-catalog-hierarchy-api-1.0.0", JsonSerializer.SerializeToNode(properties.Value, options)));

        var works = Assert.IsType<JsonHttpResult<WorksResponse>>(
            await FanSubCatalogEndpoints.ManageWorks(
                new DefaultHttpContext(), queries, Substitute.For<IAuthorizationService>(),
                intellectualPropertyId: propertyId));
        Assert.True(JsonSchemas.IsValid(
            "fansub-catalog-hierarchy-api-1.0.0", JsonSerializer.SerializeToNode(works.Value, options)));
    }

    [Fact]
    public async Task CreditCreationRejectsUnknownAccountsAndForwardsVerifiedAccounts()
    {
        var releaseId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var users = Substitute.For<IModuleUsers>();
        var commands = Substitute.For<IVersionedCommands<ReleaseCreditDraft>>();
        var request = new CreateReleaseCreditRequest(
            1, releaseId, "Translator", "Translation", ReleaseCreditScope.Release, accountId);
        users.Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<IModuleUsers.Profile>());

        Assert.IsType<BadRequest>(await FanSubReleaseCreditEndpoints.Create(
            releaseId, request, new DefaultHttpContext(), users, commands));
        await commands.DidNotReceive().Create(Arg.Any<ReleaseCreditDraft>(), Arg.Any<CancellationToken>());

        users.Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new IModuleUsers.Profile(accountId, "Translator", None)]);
        commands.Create(Arg.Any<ReleaseCreditDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        await FanSubReleaseCreditEndpoints.Create(
            releaseId, request, new DefaultHttpContext(), users, commands);
        await commands.Received(1).Create(
            Arg.Is<ReleaseCreditDraft>(draft => draft.AccountId == accountId && draft.ReleaseId == releaseId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreditCreationRejectsEmptyAccountAndCreatesUnlinkedCredits()
    {
        var releaseId = Guid.NewGuid();
        var users = Substitute.For<IModuleUsers>();
        var commands = Substitute.For<IVersionedCommands<ReleaseCreditDraft>>();
        var request = new CreateReleaseCreditRequest(
            1, Guid.NewGuid(), "Translator", "Translation", ReleaseCreditScope.Release, Guid.Empty);
        var http = new DefaultHttpContext();

        Assert.IsType<BadRequest>(await FanSubReleaseCreditEndpoints.Create(releaseId, request, http, users, commands));
        await users.DidNotReceiveWithAnyArgs().Find(default!, default);
        var creditId = Guid.NewGuid();
        commands.Create(Arg.Any<ReleaseCreditDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(creditId, 1)));
        var created = Assert.IsType<Created<VersionedSavedResponse>>(await FanSubReleaseCreditEndpoints.Create(
            releaseId, request with { AccountId = null }, http, users, commands));
        Assert.Equal(creditId, created.Value!.Id);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task TranslationAccountSearchTrimsAndBoundsQueriesAndReturnsOnlyPublicLabels()
    {
        var users = Substitute.For<IModuleUsers>();
        var id = Guid.NewGuid();
        users.SearchPublicLabels(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([new IModuleUsers.PublicAccountLabel(id, "Translator#abc12345")]);

        var invalid = await FanSubReleaseEditorEndpoints.SearchAccounts(
            new DefaultHttpContext(),
            users,
            "x");
        Assert.IsType<BadRequest>(invalid);
        await users.DidNotReceive().SearchPublicLabels(
            Arg.Any<string>(),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());

        var http = new DefaultHttpContext();
        var result = Assert.IsType<JsonHttpResult<TranslationAccountChoicesResponse>>(
            await FanSubReleaseEditorEndpoints.SearchAccounts(http, users, "  alex  "));

        Assert.Equal(new TranslationAccountChoice(id, "Translator#abc12345"), Assert.Single(result.Value!.Items));
        await users.Received(1).SearchPublicLabels("alex", 20, http.RequestAborted);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task UpdateIntellectualPropertyPreservesItsHeaderImage()
    {
        var id = Guid.NewGuid();
        var headerImageId = Guid.NewGuid();
        var coverImageId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(
                id,
                4,
                "Example",
                "Description",
                headerImageId,
                false,
                coverImageId)));
        var commands = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        commands.Update(id, 4, Arg.Any<IntellectualPropertyDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());

        await FanSubCatalogEndpoints.UpdateIntellectualProperty(
            id,
            new UpdateIntellectualPropertyRequest("Updated", "Updated description", 4),
            new DefaultHttpContext(),
            queries,
            commands);

        await commands.Received(1).Update(
            id,
            4,
            Arg.Is<IntellectualPropertyDraft>(draft =>
                draft.Name == "Updated"
                && draft.Description == "Updated description"
                && draft.HeaderImageId == Some(headerImageId)
                && draft.CoverImageId == Some(coverImageId)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PropertyAndWorkUpdatesRejectMissingOwnersAndInvalidProgress()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var properties = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        var works = Substitute.For<IVersionedCommands<WorkDraft>>();
        var http = new DefaultHttpContext();
        Assert.IsType<NotFound>(await FanSubCatalogEndpoints.UpdateIntellectualProperty(
            propertyId, new("Name", "", 1), http, queries, properties));
        Assert.IsType<NotFound>(await FanSubCatalogEndpoints.UpdateWork(
            propertyId, workId, new("Name", "", WorkKind.Manga, 1), http, queries, works));
        queries.FindWork(workId, Arg.Any<CancellationToken>()).Returns(Some(new WorkListing(
            workId, 1, propertyId, "Property", "Work", "", WorkKind.Manga, false)));
        Assert.IsType<BadRequest>(await FanSubCatalogEndpoints.UpdateWork(
            propertyId, workId, new("Name", "", WorkKind.Manga, 1, TranslationProgress: [null!]),
            http, queries, works));
        await properties.DidNotReceiveWithAnyArgs().Update(default, default, default!, default);
        await works.DidNotReceiveWithAnyArgs().Update(default, default, default!, default);
    }

    [Fact]
    public async Task UpdateWorkPreservesItsCoverImage()
    {
        var intellectualPropertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var coverImageId = Guid.NewGuid();
        var progress = new WorkTranslationProgress("ja", Some(2), Some(300), Some(2), Some(20));
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkListing(
                workId,
                4,
                intellectualPropertyId,
                "Example",
                "Work",
                "Description",
                WorkKind.Manga,
                false,
                coverImageId,
                WorkStatus.Planned,
                [progress])));
        var commands = Substitute.For<IVersionedCommands<WorkDraft>>();
        commands.Update(workId, 4, Arg.Any<WorkDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());

        await FanSubCatalogEndpoints.UpdateWork(
            intellectualPropertyId,
            workId,
            new UpdateWorkRequest("Updated", "Updated description", WorkKind.AnimeSeries, 4),
            new DefaultHttpContext(),
            queries,
            commands);

        await commands.Received(1).Update(
            workId,
            4,
            Arg.Is<WorkDraft>(draft =>
                draft.Name == "Updated"
                && draft.Description == "Updated description"
                && draft.Kind == WorkKind.AnimeSeries
                && draft.IntellectualPropertyId == intellectualPropertyId
                && draft.CoverImageId == Some(coverImageId)
                && draft.Status == WorkStatus.Planned
                && draft.TranslationProgress.SequenceEqual(new[] { progress })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateWorkCanChangeStatusAndClearProgress()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var progress = new WorkTranslationProgress("ja", Some(2), None, None, None);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWork(workId, Arg.Any<CancellationToken>()).Returns(Some(new WorkListing(
            workId, 3, propertyId, "IP", "Novel", "", WorkKind.LightNovel, false, null,
            WorkStatus.Planned, [progress])));
        var commands = Substitute.For<IVersionedCommands<WorkDraft>>();
        commands.Update(workId, 3, Arg.Any<WorkDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var request = new UpdateWorkRequest("Novel", "", WorkKind.LightNovel, 3, WorkStatus.Closed, []);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-hierarchy-api-1.0.0",
            JsonSerializer.SerializeToNode(request, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await FanSubCatalogEndpoints.UpdateWork(propertyId, workId, request, new DefaultHttpContext(), queries, commands);
        await commands.Received(1).Update(workId, 3, Arg.Is<WorkDraft>(draft =>
            draft.Status == WorkStatus.Closed && draft.TranslationProgress.IsEmpty), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_ForwardsTheObservedVersionToVersionedCommands()
    {
        var commands = Substitute.For<IVersionedCommands<GenreDraft>>();
        var id = Guid.NewGuid();
        var request = new UpdateGenreRequest("Mystery", 4);
        commands.Update(id, 4, new GenreDraft("Mystery"), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());

        await FanSubGenreEndpoints.Update(id, request, new DefaultHttpContext(), commands);

        await commands.Received(1).Update(
            id,
            4,
            new GenreDraft("Mystery"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateCatalogAlias_ForwardsTheObservedVersionAndOwnerToVersionedCommands()
    {
        var commands = Substitute.For<IVersionedCommands<CatalogAliasDraft>>();
        var id = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var request = new UpdateCatalogAliasRequest(
            ownerId,
            CatalogAliasOwnerScope.Work,
            "Alternate title",
            7);
        commands.Update(id, 7, Arg.Any<CatalogAliasDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());

        await FanSubCatalogEndpoints.UpdateCatalogAlias(id, request, new DefaultHttpContext(), commands);

        await commands.Received(1).Update(
            id,
            7,
            new CatalogAliasDraft(ownerId, CatalogAliasOwnerScope.Work, "Alternate title"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateTeam_ForwardsTheObservedVersionAndProfileToVersionedCommands()
    {
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        var id = Guid.NewGuid();
        var members = new[] { "Alice", "Bob" };
        var request = new UpdateFanSubTeamRequest(
            "Example",
            "EXAMPLE",
            members,
            "https://example.org",
            "A translation team.",
            null,
            3);
        commands.Update(id, 3, Arg.Any<FanSubTeamDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());

        await FanSubTeamEndpoints.Update(id, request, new DefaultHttpContext(), commands);

        await commands.Received(1).Update(
            id,
            3,
            Arg.Is<FanSubTeamDraft>(draft =>
                draft.FullName == "Example"
                && draft.ShortCode == "EXAMPLE"
                && draft.Members.SequenceEqual(members)
                && draft.WebsiteUrl == Some("https://example.org")
                && draft.Description == "A translation team."
                && draft.LogoId.IsNone()),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("\"Alice\"")]
    [InlineData("[1]")]
    [InlineData("[{}]")]
    [InlineData("[{\"name\":1}]")]
    public async Task UpdateTeamRejectsInvalidMemberShapes(string membersJson)
    {
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        var request = new UpdateFanSubTeamRequest(
            "Example",
            "EXAMPLE",
            JsonSerializer.Deserialize<JsonElement>(membersJson),
            null,
            "A translation team.",
            null,
            3);

        var result = Assert.IsType<ProblemHttpResult>(
            await FanSubTeamEndpoints.Update(Guid.NewGuid(), request, new DefaultHttpContext(), commands));

        Assert.Equal(400, result.StatusCode);
        Assert.Contains("members", Assert.IsType<HttpValidationProblemDetails>(result.ProblemDetails).Errors.Keys);
        await commands.DidNotReceive().Update(
            Arg.Any<Guid>(),
            Arg.Any<long>(),
            Arg.Any<FanSubTeamDraft>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateTeamAcceptsStringAndNamedObjectMembers()
    {
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        var expectedNames = new[] { "Alice", "Bob", "Carol" };
        var expectedStatuses = new[]
        {
            FanSubTeamMemberStatus.Active,
            FanSubTeamMemberStatus.Inactive,
            FanSubTeamMemberStatus.Active
        };
        var request = new UpdateFanSubTeamRequest(
            "Example",
            "EXAMPLE",
            JsonSerializer.Deserialize<JsonElement>(
                """["Alice",{"name":"Bob","status":"Inactive"},{"Name":"Carol","Status":"Active"}]"""),
            null,
            "A translation team.",
            null,
            3);
        commands.Update(Arg.Any<Guid>(), 3, Arg.Any<FanSubTeamDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());

        await FanSubTeamEndpoints.Update(Guid.NewGuid(), request, new DefaultHttpContext(), commands);

        await commands.Received(1).Update(
            Arg.Any<Guid>(),
            3,
            Arg.Is<FanSubTeamDraft>(draft =>
                draft.Members.SequenceEqual(expectedNames)
                && draft.MemberStatuses.HasValue
                && draft.MemberStatuses.Value.SequenceEqual(expectedStatuses)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateWork_ReturnsNotFoundWhenTheWorkBelongsToAnotherIntellectualProperty()
    {
        var intellectualPropertyId = Guid.NewGuid();
        var otherIntellectualPropertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWork(workId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkListing(
                workId,
                2,
                otherIntellectualPropertyId,
                "Another property",
                "Work name",
                string.Empty,
                WorkKind.Manga,
                false)));
        var commands = Substitute.For<IVersionedCommands<WorkDraft>>();

        var result = await FanSubCatalogEndpoints.UpdateWork(
            intellectualPropertyId,
            workId,
            new UpdateWorkRequest("Updated name", string.Empty, WorkKind.Manga, 2),
            new DefaultHttpContext(),
            queries,
            commands);

        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceive().Update(
            workId,
            2,
            Arg.Any<WorkDraft>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateReleaseForwardsItsExistingWorkUnitAndLocale()
    {
        var id = Guid.NewGuid();
        var workUnitId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindRelease(id, Arg.Any<CancellationToken>())
            .Returns(Some(new ReleaseListing(
                id,
                3,
                workUnitId,
                "Chapter 1",
                Guid.NewGuid(),
                "Work",
                Guid.NewGuid(),
                "Property",
                "en",
                ReleaseStatus.Draft,
                "Old description",
                false)));
        var commands = Substitute.For<IVersionedCommands<ReleaseDraft>>();
        commands.Update(id, 3, Arg.Any<ReleaseDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());

        await FanSubReleaseEndpoints.Update(
            id,
            new UpdateReleaseRequest("New description", 3),
            new DefaultHttpContext(),
            queries,
            commands);

        await commands.Received(1).Update(
            id,
            3,
            new ReleaseDraft(workUnitId, "en", "New description"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReleaseManagementIncludesLifecycleSnapshots()
    {
        var id = Guid.NewGuid();
        var context = new DefaultHttpContext();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListReleases(Arg.Any<ListRequest>(), None, None, DeletionState.Active,
                context.RequestAborted, true)
            .Returns(new PagedResult<ReleaseListing>(1, 1, 1, 20,
                Some<IEnumerable<ReleaseListing>>([new ReleaseListing(
                    id, 2, Guid.NewGuid(), "Episode", Guid.NewGuid(), "Work",
                    Guid.NewGuid(), "Property", "en-US", ReleaseStatus.Draft, "", false,
                    WorkKind.AnimeSeries, 9)])));

        var result = Assert.IsType<JsonHttpResult<ReleasesResponse>>(
            await FanSubReleaseEndpoints.Manage(
                context, queries, Substitute.For<IAuthorizationService>()));

        await queries.Received(1).ListReleases(
            Arg.Any<ListRequest>(), None, None, DeletionState.Active, context.RequestAborted, true);
        Assert.Equal(9, Assert.Single(result.Value!.Items.Items).LifecycleToken);
    }

    [Fact]
    public async Task UpdateReleaseReturnsNotFoundWhenTheReleaseIsNotVisible()
    {
        var id = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindRelease(id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<ReleaseListing>>(None));
        var commands = Substitute.For<IVersionedCommands<ReleaseDraft>>();

        var result = await FanSubReleaseEndpoints.Update(
            id,
            new UpdateReleaseRequest("New description", 1),
            new DefaultHttpContext(),
            queries,
            commands);

        Assert.Equal(
            StatusCodes.Status404NotFound,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceive().Update(
            id,
            1,
            Arg.Any<ReleaseDraft>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateWorkUnit_ReturnsNotFoundWhenTheUnitBelongsToAnotherWork()
    {
        var workId = Guid.NewGuid();
        var otherWorkId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWorkUnit(unitId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkUnitListing(unitId, 2, otherWorkId, "Other work", "Unit", 0, false)));
        var commands = Substitute.For<IVersionedCommands<WorkUnitDraft>>();

        var result = await FanSubCatalogEndpoints.UpdateWorkUnit(
            workId,
            unitId,
            new UpdateWorkUnitRequest("Updated unit", 0, 2),
            new DefaultHttpContext(),
            queries,
            commands);

        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceive().Update(
            unitId,
            2,
            Arg.Any<WorkUnitDraft>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateWorkRelationship_ReturnsNotFoundWhenItsEndpointDoesNotMatchTheRoute()
    {
        var sourceWorkId = Guid.NewGuid();
        var targetWorkId = Guid.NewGuid();
        var otherTargetWorkId = Guid.NewGuid();
        var relationId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindWorkRelationship(relationId, Arg.Any<CancellationToken>())
            .Returns(Some(new WorkRelationshipListing(
                relationId,
                2,
                sourceWorkId,
                "Source",
                otherTargetWorkId,
                "Other target",
                WorkRelationshipKind.Adaptation,
                false)));
        var commands = Substitute.For<IVersionedCommands<WorkRelationshipDraft>>();

        var result = await FanSubCatalogEndpoints.UpdateWorkRelationship(
            sourceWorkId,
            targetWorkId,
            relationId,
            new UpdateWorkRelationshipRequest(WorkRelationshipKind.Adaptation, 2),
            new DefaultHttpContext(),
            queries,
            commands);

        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceive().Update(
            relationId,
            2,
            Arg.Any<WorkRelationshipDraft>(),
            Arg.Any<CancellationToken>());
    }
}
