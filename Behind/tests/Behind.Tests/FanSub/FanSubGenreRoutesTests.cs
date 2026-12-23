using System.Text.Json;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Database.Modules;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.Common.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Endpoints;
using Behind.FanSub.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Behind.Tests.FanSub;

public sealed class FanSubGenreRoutesTests
{
    [Fact]
    public void ReleaseArchiveLimitHasAValidatedDescriptorDefault()
    {
        var field = Assert.Single(
            FanSubModule.Descriptor.ConfigurationFields,
            configuration => configuration.Path == "FanSub:MaxReleaseArchiveBytes");

        Assert.Equal("fansub.json", field.File);
        Assert.Equal(FanSubConfiguration.DefaultMaxReleaseArchiveBytes, field.DefaultValue.GetInt64());
        Assert.True(field.IsValid(JsonSerializer.SerializeToElement(1L)));
        Assert.False(field.IsValid(JsonSerializer.SerializeToElement(0L)));
        Assert.False(field.IsValid(JsonSerializer.SerializeToElement(
            FanSubConfiguration.MaxReleaseArchiveBytesLimit + 1)));
    }

    [Fact]
    public async Task GenreRoutesRequireTheirManagementGrantsAndModuleAvailabilityMetadata()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddFanSub();
        builder.Services.AddSingleton(Substitute.For<IModuleUsers>());
        builder.Services.AddSingleton(Substitute.For<IModuleIdentity>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        builder.Services.AddSingleton(Substitute.For<IContentLinks>());
        builder.Services.AddAuthorization();
        await using var application = builder.Build();
        application.UseFanSub();

        var endpoints = ((IEndpointRouteBuilder)application).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();
        Assert.All(endpoints, endpoint =>
        {
            Assert.Equal(
                FanSubModule.Descriptor.Key,
                endpoint.Metadata.GetMetadata<ModuleEndpoint>()?.Key);
            Assert.True(
                endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
                || endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count > 0,
                $"Endpoint '{endpoint.RoutePattern.RawText}' must require authorization or explicitly allow anonymous access.");
        });
        RouteEndpoint Find(string path, string method) =>
            Assert.Single(endpoints, endpoint =>
                endpoint.RoutePattern.RawText == path
                && endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

        var publicList = Find("/fansub/genres", "GET");
        var catalogIndex = Find("/fansub/catalog/intellectual-properties", "GET");
        var catalogReleases = Find("/fansub/catalog/intellectual-properties/{id:guid}/releases", "GET");
        var publicPropertyCover = Find(
            "/fansub/catalog/intellectual-properties/{id:guid}/cover-images/{imageId:guid}",
            "GET");
        var publicWorkCover = Find(
            "/fansub/catalog/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}/cover-images/{imageId:guid}",
            "GET");
        var publicWorkUnitCover = Find(
            "/fansub/catalog/intellectual-properties/{intellectualPropertyId:guid}/works/{workId:guid}/units/{id:guid}/cover-images/{imageId:guid}",
            "GET");
        var managerList = Find("/fansub/manage/genres", "GET");
        var create = Find("/fansub/manage/genres", "POST");
        var update = Find("/fansub/manage/genres/{id:guid}", "POST");
        var delete = Find("/fansub/manage/genres/{id:guid}/delete", "POST");
        var restore = Find("/fansub/manage/genres/{id:guid}/restore", "POST");
        var hardDelete = Find("/fansub/manage/genres/{id:guid}/hard/delete", "POST");
        var observedDelete = Find("/fansub/manage/genres/{id:guid}/delete/observed", "POST");
        var observedRestore = Find("/fansub/manage/genres/{id:guid}/restore/observed", "POST");
        var observedHardDelete = Find("/fansub/manage/genres/{id:guid}/hard/delete/observed", "POST");
        var observedGenre = Find("/fansub/manage/genres/{id:guid}/lifecycle", "GET");
        var properties = Find("/fansub/manage/intellectual-properties", "GET");
        var createProperty = Find("/fansub/manage/intellectual-properties", "POST");
        var uploadPropertyCover = Find("/fansub/manage/intellectual-properties/{id:guid}/cover-image", "POST");
        var removePropertyCover = Find("/fansub/manage/intellectual-properties/{id:guid}/cover-image/remove", "POST");
        var managePropertyCover = Find(
            "/fansub/manage/intellectual-properties/{id:guid}/cover-images/{imageId:guid}",
            "GET");
        var aliases = Find("/fansub/manage/catalog-aliases", "GET");
        var createAlias = Find("/fansub/manage/catalog-aliases", "POST");
        var updateAlias = Find("/fansub/manage/catalog-aliases/{id:guid}", "POST");
        var deleteAlias = Find("/fansub/manage/catalog-aliases/{id:guid}/delete", "POST");
        var restoreAlias = Find("/fansub/manage/catalog-aliases/{id:guid}/restore", "POST");
        var hardDeleteAlias = Find("/fansub/manage/catalog-aliases/{id:guid}/hard/delete", "POST");
        var releases = Find("/fansub/manage/releases", "GET");
        var createRelease = Find("/fansub/manage/releases", "POST");
        var updateRelease = Find("/fansub/manage/releases/{id:guid}", "POST");
        var publishRelease = Find("/fansub/manage/releases/{id:guid}/publish", "POST");
        var discardRelease = Find("/fansub/manage/releases/{id:guid}/discard", "POST");
        var checklistItems = Find("/fansub/manage/releases/{releaseId:guid}/checklist-items", "GET");
        var createChecklistItem = Find("/fansub/manage/releases/{releaseId:guid}/checklist-items", "POST");
        var updateChecklistItem = Find(
            "/fansub/manage/releases/{releaseId:guid}/checklist-items/{id:guid}",
            "POST");
        var deleteChecklistItem = Find(
            "/fansub/manage/releases/{releaseId:guid}/checklist-items/{id:guid}/delete",
            "POST");
        var releaseTeams = Find("/fansub/manage/releases/{releaseId:guid}/teams", "GET");
        var addReleaseTeam = Find("/fansub/manage/releases/{releaseId:guid}/teams", "POST");
        var removeReleaseTeam = Find(
            "/fansub/manage/releases/{releaseId:guid}/teams/{id:guid}/delete",
            "POST");
        var submitRelease = Find("/fansub/manage/releases/{releaseId:guid}/submit", "POST");
        var translationWorkUnits = Find("/fansub/translation/work-units", "GET");
        var translationTeams = Find("/fansub/translation/teams", "GET");
        var translationAccounts = Find("/fansub/translation/accounts", "GET");
        var downloadReleaseArchive = Find("/fansub/downloads/{fileId:guid}", "GET");
        var downloadCurrentArchive = Find("/fansub/reader/releases/{releaseId:guid}/archive", "GET");
        var uploadReleasePage = Find(
            "/fansub/teams/{teamId:guid}/releases/{releaseId:guid}/pages",
            "POST");
        var importReleasePages = Find(
            "/fansub/teams/{teamId:guid}/releases/{releaseId:guid}/pages/import",
            "POST");
        var reorderReleasePages = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/reorder",
            "POST");
        var reorderReleasePagesVersioned = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/reorder/versioned",
            "POST");
        var listReleasePages = Find("/fansub/manage/releases/{releaseId:guid}/pages", "GET");
        var previewReleasePage = Find("/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}", "GET");
        var createDraftPreviewUrl = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}/preview-url",
            "GET");
        var draftPreviewImage = Find("/fansub/pages/draft-preview/{token}", "GET");
        var readerRelease = Find("/fansub/reader/releases/{releaseId:guid}", "GET");
        var publishedPageImage = Find("/fansub/pages/images/{pageId:guid}", "GET");
        var deleteReleasePage = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}/delete",
            "POST");
        var deleteReleasePageVersioned = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}/delete/versioned",
            "POST");
        var restoreReleasePage = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}/restore",
            "POST");
        var hardDeleteReleasePage = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}/hard/delete",
            "POST");
        var observedDeleteReleasePage = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}/delete/observed",
            "POST");
        var observedRestoreReleasePage = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}/restore/observed",
            "POST");
        var observedHardDeleteReleasePage = Find(
            "/fansub/manage/releases/{releaseId:guid}/pages/{pageId:guid}/hard/delete/observed",
            "POST");
        var listReleaseDeliveries = Find("/fansub/manage/releases/{releaseId:guid}/deliveries", "GET");
        var observedDeleteReleaseDelivery = Find(
            "/fansub/manage/releases/{releaseId:guid}/deliveries/{itemId:guid}/delete/observed",
            "POST");
        var observedHardDeleteReleaseDelivery = Find(
            "/fansub/manage/releases/{releaseId:guid}/deliveries/{itemId:guid}/hard/delete/observed",
            "POST");
        var deleteRelease = Find("/fansub/manage/releases/{id:guid}/delete", "POST");
        var restoreRelease = Find("/fansub/manage/releases/{id:guid}/restore", "POST");
        var hardDeleteRelease = Find("/fansub/manage/releases/{id:guid}/hard/delete", "POST");
        var observedDeleteRelease = Find("/fansub/manage/releases/{id:guid}/delete/observed", "POST");
        var observedRestoreRelease = Find("/fansub/manage/releases/{id:guid}/restore/observed", "POST");
        var observedHardDeleteRelease = Find("/fansub/manage/releases/{id:guid}/hard/delete/observed", "POST");
        var observeRelease = Find("/fansub/manage/releases/{id:guid}/lifecycle", "GET");
        var observedDeleteAlias = Find("/fansub/manage/catalog-aliases/{id:guid}/delete/observed", "POST");
        var observeAlias = Find("/fansub/manage/catalog-aliases/{id:guid}/lifecycle", "GET");
        var observedDeleteTeam = Find("/fansub/manage/teams/{id:guid}/delete/observed", "POST");
        var observedRestoreTeam = Find("/fansub/manage/teams/{id:guid}/restore/observed", "POST");
        var observedHardDeleteTeam = Find("/fansub/manage/teams/{id:guid}/hard/delete/observed", "POST");
        var observeTeam = Find("/fansub/manage/teams/{id:guid}/lifecycle", "GET");
        var observedDeleteCredit = Find("/fansub/manage/release-credits/{id:guid}/delete/observed", "POST");
        var observeCredit = Find("/fansub/manage/release-credits/{id:guid}/lifecycle", "GET");
        var createWork = Find(
            "/fansub/manage/intellectual-properties/{intellectualPropertyId:guid}/works",
            "POST");
        var updateWork = Find(
            "/fansub/manage/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}",
            "POST");
        var uploadWorkCover = Find(
            "/fansub/manage/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}/cover-image",
            "POST");
        var removeWorkCover = Find(
            "/fansub/manage/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}/cover-image/remove",
            "POST");
        var manageWorkCover = Find(
            "/fansub/manage/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}/cover-images/{imageId:guid}",
            "GET");
        var uploadWorkUnitCover = Find("/fansub/manage/works/{workId:guid}/units/{id:guid}/cover-image", "POST");
        var removeWorkUnitCover = Find("/fansub/manage/works/{workId:guid}/units/{id:guid}/cover-image/remove", "POST");
        var manageWorkUnitCover = Find(
            "/fansub/manage/works/{workId:guid}/units/{id:guid}/cover-images/{imageId:guid}",
            "GET");
        var workList = Find("/fansub/manage/works", "GET");
        var units = Find("/fansub/manage/works/{workId:guid}/units", "GET");
        var createUnit = Find("/fansub/manage/works/{workId:guid}/units", "POST");
        var updateUnit = Find("/fansub/manage/works/{workId:guid}/units/{id:guid}", "POST");
        var groups = Find("/fansub/manage/works/{workId:guid}/groups", "GET");
        var createGroup = Find("/fansub/manage/works/{workId:guid}/groups", "POST");
        var updateGroup = Find("/fansub/manage/works/{workId:guid}/groups/{id:guid}", "POST");
        var assignGroup = Find("/fansub/manage/works/{workId:guid}/units/{id:guid}/group", "POST");
        var relationships = Find("/fansub/manage/works/{workId:guid}/relationships", "GET");
        var createRelationship = Find(
            "/fansub/manage/works/{sourceWorkId:guid}/relationships/{targetWorkId:guid}",
            "POST");
        var updateRelationship = Find(
            "/fansub/manage/works/{sourceWorkId:guid}/relationships/{targetWorkId:guid}/{id:guid}",
            "POST");
        var teams = Find("/fansub/manage/teams", "GET");
        var createTeam = Find("/fansub/manage/teams", "POST");
        var updateTeam = Find("/fansub/manage/teams/{id:guid}", "POST");
        var uploadTeamLogo = Find("/fansub/manage/teams/{id:guid}/logo", "POST");
        var removeTeamLogo = Find("/fansub/manage/teams/{id:guid}/logo/remove", "POST");
        var managementTeamLogo = Find("/fansub/manage/teams/{id:guid}/logos/{logoId:guid}", "GET");
        var deleteTeam = Find("/fansub/manage/teams/{id:guid}/delete", "POST");
        var restoreTeam = Find("/fansub/manage/teams/{id:guid}/restore", "POST");
        var hardDeleteTeam = Find("/fansub/manage/teams/{id:guid}/hard/delete", "POST");
        var submitTeamRegistration = Find("/fansub/team-registration-requests", "POST");
        var registrations = Find("/fansub/manage/team-registration-requests", "GET");
        var registration = Find("/fansub/manage/team-registration-requests/{id:guid}", "GET");
        var reviewRegistration = Find("/fansub/manage/team-registration-requests/{id:guid}/review", "POST");
        var requestCurrentRegistration = Find("/fansub/manage/team-registration-requests/{id:guid}/current-profile-review", "POST");
        var submissions = Find("/fansub/manage/release-submissions", "GET");
        var submission = Find("/fansub/manage/release-submissions/{id:guid}", "GET");
        var reviewSubmission = Find("/fansub/manage/release-submissions/{id:guid}/review", "POST");
        var teamAccountSearch = Find("/fansub/manage/team-accounts", "GET");
        var teamAccountLinks = Find("/fansub/manage/teams/{teamId:guid}/account-links", "GET");
        var assignTeamAccount = Find("/fansub/manage/teams/{teamId:guid}/account-links/assign", "POST");
        var removeManagedTeamAccount = Find(
            "/fansub/manage/teams/{teamId:guid}/account-links/{id:guid}/remove",
            "POST");
        var requestTeamAccountLink = Find("/fansub/manage/teams/{teamId:guid}/account-links", "POST");
        var removeTeamAccountLink = Find("/fansub/manage/team-member-account-links/{id:guid}/remove", "POST");
        var accountLinkRequests = Find("/fansub/manage/team-member-account-links", "GET");
        var accountLinkRequest = Find("/fansub/manage/team-member-account-links/{id:guid}", "GET");
        var reviewAccountLink = Find("/fansub/manage/team-member-account-links/{id:guid}/review", "POST");
        var workTeamAssignments = Find("/fansub/manage/works/{workId:guid}/team-assignments", "GET");
        var workTeamChoices = Find("/fansub/manage/works/{workId:guid}/team-choices", "GET");
        var assignWorkTeam = Find("/fansub/manage/works/{workId:guid}/team-assignments", "POST");
        var removeWorkTeam = Find(
            "/fansub/manage/works/{workId:guid}/team-assignments/{assignmentId:guid}/remove",
            "POST");

        Assert.Equal(FanSubModuleNames.CatalogReadGrant, publicList.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogReadGrant, catalogIndex.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.All(
            [publicPropertyCover, publicWorkCover, publicWorkUnitCover],
            endpoint => Assert.Equal(
                FanSubModuleNames.CatalogReadGrant,
                endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy));
        Assert.Equal(FanSubModuleNames.TranslationReadGrant, catalogReleases.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, managerList.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, create.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, update.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogDeleteGrant, delete.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, restore.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, hardDelete.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogDeleteGrant, observedDelete.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, observedRestore.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, observedHardDelete.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, observedGenre.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, properties.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, createProperty.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.All(
            [uploadPropertyCover, removePropertyCover, managePropertyCover, uploadWorkCover,
                removeWorkCover, manageWorkCover, uploadWorkUnitCover, removeWorkUnitCover, manageWorkUnitCover],
            endpoint => Assert.Equal(
                FanSubModuleNames.CatalogWriteGrant,
                endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy));
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, aliases.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, createAlias.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, updateAlias.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogDeleteGrant, deleteAlias.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, restoreAlias.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, hardDeleteAlias.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TranslationWriteGrant, releases.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TranslationWriteGrant, createRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TranslationWriteGrant, updateRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            publishRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            [FanSubModuleNames.TranslationWriteGrant, FanSubModuleNames.TranslationDeleteGrant],
            discardRelease.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(metadata => metadata.Policy));
        Assert.All(
            [checklistItems, createChecklistItem, updateChecklistItem, deleteChecklistItem,
                releaseTeams, addReleaseTeam, removeReleaseTeam, submitRelease,
                translationWorkUnits, translationTeams, translationAccounts],
            endpoint => Assert.Equal(
                FanSubModuleNames.TranslationWriteGrant,
                endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy));
        Assert.Equal(
            FanSubModuleNames.TranslationReadGrant,
            downloadReleaseArchive.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationReadGrant,
            downloadCurrentArchive.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        var archiveDownloadResponse = Assert.Single(
            downloadReleaseArchive.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
            response => response.StatusCode == 200);
        Assert.Contains("application/zip", archiveDownloadResponse.ContentTypes);
        Assert.DoesNotContain("application/json", archiveDownloadResponse.ContentTypes);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            uploadReleasePage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            importReleasePages.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            reorderReleasePages.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            reorderReleasePagesVersioned.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            listReleasePages.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            previewReleasePage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            createDraftPreviewUrl.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Empty(draftPreviewImage.Metadata.GetOrderedMetadata<IAuthorizeData>());
        Assert.NotNull(draftPreviewImage.Metadata.GetMetadata<IAllowAnonymous>());
        var draftPreviewImageResponse = Assert.Single(
            draftPreviewImage.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
            response => response.StatusCode == 200);
        Assert.Contains("application/octet-stream", draftPreviewImageResponse.ContentTypes);
        Assert.DoesNotContain("application/json", draftPreviewImageResponse.ContentTypes);
        Assert.Equal(
            FanSubModuleNames.TranslationReadGrant,
            readerRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationReadGrant,
            publishedPageImage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationDeleteGrant,
            deleteReleasePage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationDeleteGrant,
            deleteReleasePageVersioned.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            ManagedListExtensions.DeletedRecordsGrant,
            restoreReleasePage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            ManagedListExtensions.DeletedRecordsGrant,
            hardDeleteReleasePage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationDeleteGrant,
            observedDeleteReleasePage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            ManagedListExtensions.DeletedRecordsGrant,
            observedRestoreReleasePage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            ManagedListExtensions.DeletedRecordsGrant,
            observedHardDeleteReleasePage.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationWriteGrant,
            listReleaseDeliveries.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TranslationDeleteGrant,
            observedDeleteReleaseDelivery.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            ManagedListExtensions.DeletedRecordsGrant,
            observedHardDeleteReleaseDelivery.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.True(JsonSchemas.IsValid(
            "fansub-release-download-1.0.0",
            JsonSerializer.SerializeToNode(new { maxBytes = 128 })));
        Assert.False(JsonSchemas.IsValid(
            "fansub-release-download-1.0.0",
            JsonSerializer.SerializeToNode(new { maxBytes = 0 })));
        var accountId = Guid.NewGuid();
        Assert.True(JsonSchemas.IsValid(
            "fansub-team-account-management-api-1.0.0",
            JsonSerializer.SerializeToNode(new { teamVersion = 2, memberIndex = 0, accountId })));
        Assert.False(JsonSchemas.IsValid(
            "fansub-team-account-management-api-1.0.0",
            JsonSerializer.SerializeToNode(new { teamVersion = 2, memberIndex = -1, accountId })));
        Assert.True(JsonSchemas.IsValid(
            "fansub-team-account-management-api-1.0.0",
            JsonSerializer.SerializeToNode(new
            {
                accounts = new[] { new { id = accountId, label = "Public account" } }
            })));
        Assert.True(JsonSchemas.IsValid(
            "fansub-team-account-management-api-1.0.0",
            JsonSerializer.SerializeToNode(new
            {
                links = new
                {
                    total = 1,
                    page = 1,
                    pageCount = 1,
                    pageSize = 20,
                    items = new[]
                    {
                        new
                        {
                            id = Guid.NewGuid(),
                            version = 1,
                            teamId = Guid.NewGuid(),
                            teamVersion = 2,
                            memberIndex = 0,
                            memberName = "Translator",
                            accountId,
                            requestedBy = Guid.NewGuid(),
                            status = 1,
                            reviewedBy = (Guid?)null,
                            reviewedAt = (DateTimeOffset?)null,
                            decisionNote = (string?)null,
                            removalRequestedBy = (Guid?)null,
                            removalRequestedAt = (DateTimeOffset?)null,
                            accountLabel = "Public account"
                        }
                    }
                }
            })));
        var workId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        Assert.True(JsonSchemas.IsValid(
            "fansub-work-team-assignments-api-1.0.0",
            JsonSerializer.SerializeToNode(new { teamId, expectedTeamVersion = 2 })));
        Assert.False(JsonSchemas.IsValid(
            "fansub-work-team-assignments-api-1.0.0",
            JsonSerializer.SerializeToNode(new { teamId, expectedTeamVersion = 0 })));
        Assert.True(JsonSchemas.IsValid(
            "fansub-work-team-assignments-api-1.0.0",
            JsonSerializer.SerializeToNode(new { expectedVersion = 1 })));
        Assert.True(JsonSchemas.IsValid(
            "fansub-work-team-assignments-api-1.0.0",
            JsonSerializer.SerializeToNode(new { id = Guid.NewGuid(), version = 2 })));
        Assert.True(JsonSchemas.IsValid(
            "fansub-work-team-assignments-api-1.0.0",
            JsonSerializer.SerializeToNode(new { reason = "version-conflict" })));
        Assert.True(JsonSchemas.IsValid(
            "fansub-work-team-assignments-api-1.0.0",
            JsonSerializer.SerializeToNode(new
            {
                items = new
                {
                    total = 1,
                    page = 1,
                    pageCount = 1,
                    pageSize = 20,
                    items = new[]
                    {
                        new
                        {
                            id = Guid.NewGuid(),
                            version = 1,
                            workId,
                            teamId,
                            teamVersion = 2,
                            teamFullName = "Translation Team",
                            teamShortCode = "TT",
                            teamIsDeleted = false
                        }
                    }
                }
            })));
        Assert.True(JsonSchemas.IsValid(
            "fansub-work-team-assignments-api-1.0.0",
            JsonSerializer.SerializeToNode(new
            {
                items = new
                {
                    total = 1,
                    page = 1,
                    pageCount = 1,
                    pageSize = 20,
                    items = new[]
                    {
                        new
                        {
                            id = teamId,
                            version = 2,
                            fullName = "Translation Team",
                            shortCode = "TT"
                        }
                    }
                }
            })));
        Assert.Equal(FanSubModuleNames.TranslationDeleteGrant, deleteRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, restoreRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, hardDeleteRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TranslationDeleteGrant, observedDeleteRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, observedRestoreRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, observedHardDeleteRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogDeleteGrant, observedDeleteAlias.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, observeAlias.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TeamDeleteGrant, observedDeleteTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, observedRestoreTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, observedHardDeleteTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TeamWriteGrant, observeTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TranslationWriteGrant, observedDeleteCredit.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TranslationWriteGrant, observeCredit.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TranslationWriteGrant, observeRelease.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, createWork.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, updateWork.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, workList.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, units.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, createUnit.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, updateUnit.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, groups.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, createGroup.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, updateGroup.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, assignGroup.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, relationships.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, createRelationship.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, updateRelationship.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TeamWriteGrant, teams.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TeamWriteGrant, createTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(FanSubModuleNames.TeamWriteGrant, updateTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        var registrationAuthorization = Assert.Single(
            submitTeamRegistration.Metadata.GetOrderedMetadata<IAuthorizeData>());
        Assert.Null(registrationAuthorization.Policy);
        var registrationResponse = Assert.Single(
            submitTeamRegistration.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
            response => response.StatusCode == 200);
        Assert.Equal(typeof(TeamRegistrationSubmissionResponse), registrationResponse.Type);
        var registrationRoute = Assert.Single(
            FanSubModule.Descriptor.Routes,
            route => route.Path == "#/fansub/register-team");
        Assert.True(registrationRoute.Open);
        Assert.All(
            [uploadTeamLogo, removeTeamLogo, managementTeamLogo],
            endpoint => Assert.Equal(
                FanSubModuleNames.TeamWriteGrant,
                endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy));
        var managementTeamLogoResponse = Assert.Single(
            managementTeamLogo.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
            response => response.StatusCode == 200);
        Assert.Contains("application/octet-stream", managementTeamLogoResponse.ContentTypes);
        Assert.DoesNotContain("application/json", managementTeamLogoResponse.ContentTypes);
        Assert.Equal(FanSubModuleNames.TeamDeleteGrant, deleteTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, restoreTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(ManagedListExtensions.DeletedRecordsGrant, hardDeleteTeam.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamRegistrationModerationGrant,
            registrations.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamRegistrationModerationGrant,
            registration.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamRegistrationModerationGrant,
            reviewRegistration.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamRegistrationModerationGrant,
            requestCurrentRegistration.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.ReleaseSubmissionModerationGrant,
            submissions.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.ReleaseSubmissionModerationGrant,
            submission.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.ReleaseSubmissionModerationGrant,
            reviewSubmission.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamWriteGrant,
            teamAccountLinks.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamWriteGrant,
            teamAccountSearch.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamWriteGrant,
            assignTeamAccount.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamWriteGrant,
            removeManagedTeamAccount.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamWriteGrant,
            requestTeamAccountLink.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamWriteGrant,
            removeTeamAccountLink.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamMemberAccountModerationGrant,
            accountLinkRequests.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamMemberAccountModerationGrant,
            accountLinkRequest.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModuleNames.TeamMemberAccountModerationGrant,
            reviewAccountLink.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.All(
            [workTeamAssignments, workTeamChoices, assignWorkTeam, removeWorkTeam],
            endpoint => Assert.Equal(
                FanSubModuleNames.CatalogWriteGrant,
                endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy));
        Assert.Contains(
            FanSubModule.Descriptor.GrantAreas,
            area => area.Area == FanSubModuleNames.TeamRegistrationModerationArea
                    && area.Audience == ModuleAudience.Administration
                    && area.Actions.SequenceEqual([GrantActions.Manage]));
        Assert.Contains(
            FanSubModule.Descriptor.GrantAreas,
            area => area.Area == FanSubModuleNames.CatalogManagementArea
                    && area.Audience == ModuleAudience.Everyone);
        Assert.Contains(
            FanSubModule.Descriptor.GrantAreas,
            area => area.Area == FanSubModuleNames.TeamManagementArea
                    && area.Audience == ModuleAudience.Everyone);
        Assert.Contains(
            FanSubModule.Descriptor.GrantAreas,
            area => area.Area == FanSubModuleNames.TranslationManagementArea
                    && area.Audience == ModuleAudience.Everyone);
        Assert.Contains(
            FanSubModule.Descriptor.GrantAreas,
            area => area.Area == FanSubModuleNames.WikiManagementArea
                    && area.Audience == ModuleAudience.Everyone);
        Assert.Contains(
            FanSubModule.Descriptor.GrantAreas,
            area => area.Area == FanSubModuleNames.ReleaseSubmissionModerationArea
                    && area.Audience == ModuleAudience.Administration
                    && area.Actions.SequenceEqual([GrantActions.Manage]));
        Assert.Contains(
            FanSubModule.Descriptor.GrantAreas,
            area => area.Area == FanSubModuleNames.TeamMemberAccountModerationArea
                    && area.Audience == ModuleAudience.Administration
                    && area.Actions.SequenceEqual([GrantActions.Manage]));
        Assert.All(endpoints, endpoint =>
            Assert.Equal(FanSubModule.Descriptor.Key, endpoint.Metadata.GetMetadata<ModuleEndpoint>()?.Key));
    }
}
