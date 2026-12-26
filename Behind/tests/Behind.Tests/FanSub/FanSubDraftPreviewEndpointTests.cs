using System.Text.Json;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubDraftPreviewEndpointTests
{
    [Fact]
    public async Task DirectDraftAndPublishedPreviewsHandleMissingOversizedAndAvailableImages()
    {
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var page = new ReleasePageListing(pageId, 2, releaseId, 4, imageId, "page.png", 0);
        var queries = Substitute.For<IFanSubReleasePageQueries>();
        var files = Substitute.For<IModuleFiles>();
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = 10 });
        var http = new DefaultHttpContext();
        queries.FindDraftPage(releaseId, 4, pageId, http.RequestAborted).Returns(None);
        queries.FindPublishedPage(pageId, http.RequestAborted).Returns(None);
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.PreviewDraftPage(
            releaseId, pageId, http, queries, files, configuration, 0));
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.PreviewDraftPage(
            releaseId, pageId, http, queries, files, configuration, 4));
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.PreviewPublishedPage(
            pageId, http, queries, files, configuration));
        queries.FindDraftPage(releaseId, 4, pageId, http.RequestAborted).Returns(Some(page));
        queries.FindPublishedPage(pageId, http.RequestAborted).Returns(Some(page));
        files.OpenScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, 10, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.PreviewDraftPage(
            releaseId, pageId, http, queries, files, configuration, 4));
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.PreviewPublishedPage(
            pageId, http, queries, files, configuration));
        files.OpenScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, 10, http.RequestAborted)
            .Returns(_ => Task.FromException<Option<IModuleFiles.FileContent>>(new ContentSizeLimitExceededException()));
        Assert.Equal(413, Assert.IsType<JsonHttpResult<ReleasePageLimitResponse>>(
            await FanSubReleasePageEndpoints.PreviewDraftPage(releaseId, pageId, http, queries, files, configuration, 4)).StatusCode);
        Assert.Equal(413, Assert.IsType<JsonHttpResult<ReleasePageLimitResponse>>(
            await FanSubReleasePageEndpoints.PreviewPublishedPage(pageId, http, queries, files, configuration)).StatusCode);
        files.OpenScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, 10, http.RequestAborted)
            .Returns(Some(new IModuleFiles.FileContent("image/png", [1, 2])));
        var draft = Assert.IsType<FileContentHttpResult>(
            await FanSubReleasePageEndpoints.PreviewDraftPage(releaseId, pageId, http, queries, files, configuration, 4));
        var published = Assert.IsType<FileContentHttpResult>(
            await FanSubReleasePageEndpoints.PreviewPublishedPage(pageId, http, queries, files, configuration));
        Assert.Equal("image/png", draft.ContentType);
        Assert.Equal(new byte[] { 1, 2 }, published.FileContents.ToArray());
    }

    [Fact]
    public async Task PreviewUrlIssuanceRequiresDraftLocaleAndScopedImage()
    {
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubReleasePageQueries>();
        var files = Substitute.For<IModuleFiles>();
        var protector = new EphemeralDataProtectionProvider();
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-12-21T19:00:00Z"));
        var http = new DefaultHttpContext();
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.CreateDraftPreviewUrl(
            releaseId, pageId, http, queries, files, protector, clock, 0));
        queries.FindDraftPage(releaseId, 4, pageId, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.CreateDraftPreviewUrl(
            releaseId, pageId, http, queries, files, protector, clock, 4));
        queries.FindDraftPage(releaseId, 4, pageId, http.RequestAborted)
            .Returns(Some(new ReleasePageListing(pageId, 1, releaseId, 4, imageId, "page.png", 0)));
        queries.FindDraftContentLocale(releaseId, 4, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.CreateDraftPreviewUrl(
            releaseId, pageId, http, queries, files, protector, clock, 4));
        queries.FindDraftContentLocale(releaseId, 4, http.RequestAborted).Returns(Some<Option<string>>(None));
        files.GetScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.CreateDraftPreviewUrl(
            releaseId, pageId, http, queries, files, protector, clock, 4));
    }

    [Fact]
    public async Task DraftPreviewUrlIsScopedShortLivedAndCanBeReadAfterAuthorization()
    {
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var page = new ReleasePageListing(pageId, 2, releaseId, 4, imageId, "page.png", 0);
        var queries = Substitute.For<IFanSubReleasePageQueries>();
        queries.FindDraftPage(releaseId, 4, pageId, Arg.Any<CancellationToken>())
            .Returns(Some(page));
        queries.FindDraftContentLocale(releaseId, 4, Arg.Any<CancellationToken>())
            .Returns(Some<Option<string>>(Some("hu-HU")));
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, CancellationToken.None)
            .Returns(Some(new IModuleFiles.FileMetadata(imageId, 1, "page.png", "image/png", 3)));
        var content = new IModuleFiles.FileContent("image/png", [1, 2, 3]);
        files.OpenScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, 1024, CancellationToken.None)
            .Returns(Some(content));
        var protectionProvider = new EphemeralDataProtectionProvider();
        var timeProvider = new ManualTimeProvider(DateTimeOffset.Parse("2026-12-21T19:00:00Z"));
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = 1024 });
        var issueContext = new DefaultHttpContext();
        issueContext.Request.PathBase = "/app";
        issueContext.Items["X-Content-Locale"] = "hu-HU";

        var issued = Assert.IsType<JsonHttpResult<ReleasePagePreviewUrlResponse>>(
            await FanSubReleasePageEndpoints.CreateDraftPreviewUrl(
                releaseId,
                pageId,
                issueContext,
                queries,
                files,
                protectionProvider,
                timeProvider,
                4));

        Assert.Equal("no-store", issueContext.Response.Headers.CacheControl);
        Assert.StartsWith("/app/fansub/pages/draft-preview/", issued.Value!.ImageUrl);
        Assert.EndsWith("?contentLocale=hu-HU", issued.Value.ImageUrl);
        Assert.Equal(timeProvider.GetUtcNow().AddSeconds(60), issued.Value.ExpiresAt);
        Assert.True(JsonSchemas.IsValid(
            "fansub-draft-preview-api-1.0.0",
            JsonSerializer.SerializeToNode(issued.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        var imageUrl = new Uri($"https://example.test{issued.Value.ImageUrl}");
        var token = Uri.UnescapeDataString(imageUrl.AbsolutePath.Split('/').Last());
        var previewContext = new DefaultHttpContext();
        previewContext.Items["X-Content-Locale"] = "hu-HU";
        previewContext.Request.QueryString = new QueryString(imageUrl.Query);

        var image = Assert.IsType<FileContentHttpResult>(
            await FanSubReleasePageEndpoints.PreviewDraftPageWithToken(
                token,
                previewContext,
                queries,
                files,
                protectionProvider,
                timeProvider,
                configuration));

        Assert.Equal("no-store", previewContext.Response.Headers.CacheControl);
        Assert.Equal("no-referrer", previewContext.Response.Headers["Referrer-Policy"]);
        Assert.Equal("image/png", image.ContentType);
        Assert.Equal(content.Bytes, image.FileContents);
        await files.Received(1).OpenScoped(
            FanSubFileTypes.ReleasePages,
            releaseId,
            imageId,
            1024,
            CancellationToken.None);
    }

    [Fact]
    public async Task DraftPreviewUrlRejectsExpiredInvalidAndChangedPages()
    {
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var page = new ReleasePageListing(pageId, 2, releaseId, 4, imageId, "page.png", 0);
        var queries = Substitute.For<IFanSubReleasePageQueries>();
        queries.FindDraftPage(releaseId, 4, pageId, Arg.Any<CancellationToken>())
            .Returns(Some(page));
        queries.FindDraftContentLocale(releaseId, 4, Arg.Any<CancellationToken>())
            .Returns(Some<Option<string>>(None));
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, CancellationToken.None)
            .Returns(Some(new IModuleFiles.FileMetadata(imageId, 1, "page.png", "image/png", 3)));
        var protectionProvider = new EphemeralDataProtectionProvider();
        var timeProvider = new ManualTimeProvider(DateTimeOffset.Parse("2026-12-21T19:00:00Z"));
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration());
        var issueContext = new DefaultHttpContext();
        var issued = Assert.IsType<JsonHttpResult<ReleasePagePreviewUrlResponse>>(
            await FanSubReleasePageEndpoints.CreateDraftPreviewUrl(
                releaseId,
                pageId,
                issueContext,
                queries,
                files,
                protectionProvider,
                timeProvider,
                4));
        var imageUrl = new Uri($"https://example.test{issued.Value!.ImageUrl}");
        var token = Uri.UnescapeDataString(imageUrl.AbsolutePath.Split('/').Last());

        timeProvider.Advance(TimeSpan.FromSeconds(60));
        var expired = await FanSubReleasePageEndpoints.PreviewDraftPageWithToken(
            token,
            new DefaultHttpContext(),
            queries,
            files,
            protectionProvider,
            timeProvider,
            configuration);
        Assert.IsType<NotFound>(expired);

        var invalid = await FanSubReleasePageEndpoints.PreviewDraftPageWithToken(
            "invalid",
            new DefaultHttpContext(),
            queries,
            files,
            protectionProvider,
            timeProvider,
            configuration);
        Assert.IsType<NotFound>(invalid);

        var changedImageId = Guid.NewGuid();
        queries.FindDraftPage(releaseId, 4, pageId, Arg.Any<CancellationToken>())
            .Returns(Some(page with { ImageId = changedImageId }));
        timeProvider.Advance(TimeSpan.FromSeconds(-1));
        var changed = await FanSubReleasePageEndpoints.PreviewDraftPageWithToken(
            token,
            new DefaultHttpContext(),
            queries,
            files,
            protectionProvider,
            timeProvider,
            configuration);
        Assert.IsType<NotFound>(changed);
        await files.DidNotReceive().OpenScoped(
            FanSubFileTypes.ReleasePages,
            releaseId,
            imageId,
            1024,
            CancellationToken.None);
    }

    [Fact]
    public async Task DraftPreviewUrlRejectsRedemptionInDifferentContentLocale()
    {
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var page = new ReleasePageListing(pageId, 2, releaseId, 4, imageId, "page.png", 0);
        var queries = Substitute.For<IFanSubReleasePageQueries>();
        queries.FindDraftPage(releaseId, 4, pageId, Arg.Any<CancellationToken>())
            .Returns(Some(page));
        queries.FindDraftContentLocale(releaseId, 4, Arg.Any<CancellationToken>())
            .Returns(Some<Option<string>>(Some("hu-HU")));
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, CancellationToken.None)
            .Returns(Some(new IModuleFiles.FileMetadata(imageId, 1, "page.png", "image/png", 3)));
        var protectionProvider = new EphemeralDataProtectionProvider();
        var timeProvider = new ManualTimeProvider(DateTimeOffset.Parse("2026-12-21T19:00:00Z"));
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration());
        var issueContext = new DefaultHttpContext();
        issueContext.Items["X-Content-Locale"] = "hu-HU";
        var issued = Assert.IsType<JsonHttpResult<ReleasePagePreviewUrlResponse>>(
            await FanSubReleasePageEndpoints.CreateDraftPreviewUrl(
                releaseId,
                pageId,
                issueContext,
                queries,
                files,
                protectionProvider,
                timeProvider,
                4));
        var imageUrl = new Uri($"https://example.test{issued.Value!.ImageUrl}");
        var token = Uri.UnescapeDataString(imageUrl.AbsolutePath.Split('/').Last());
        var previewContext = new DefaultHttpContext();
        previewContext.Items["X-Content-Locale"] = "en-US";
        previewContext.Request.QueryString = new QueryString("?contentLocale=en-US");

        var response = await FanSubReleasePageEndpoints.PreviewDraftPageWithToken(
            token,
            previewContext,
            queries,
            files,
            protectionProvider,
            timeProvider,
            configuration);

        Assert.IsType<NotFound>(response);
        await files.DidNotReceive().OpenScoped(
            FanSubFileTypes.ReleasePages,
            releaseId,
            imageId,
            1024,
            CancellationToken.None);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData(null)]
    public async Task DraftPreviewIssuanceUsesEffectiveDraftLocaleRegardlessOfManagementLocale(
        string? requestedLocale)
    {
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var page = new ReleasePageListing(pageId, 2, releaseId, 4, imageId, "page.png", 0);
        var queries = Substitute.For<IFanSubReleasePageQueries>();
        queries.FindDraftPage(releaseId, 4, pageId, Arg.Any<CancellationToken>())
            .Returns(Some(page));
        queries.FindDraftContentLocale(releaseId, 4, Arg.Any<CancellationToken>())
            .Returns(Some<Option<string>>(Some("hu-HU")));
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(FanSubFileTypes.ReleasePages, releaseId, imageId, CancellationToken.None)
            .Returns(Some(new IModuleFiles.FileMetadata(imageId, 1, "page.png", "image/png", 3)));
        var issueContext = new DefaultHttpContext();
        if (requestedLocale is not null)
        {
            issueContext.Items["X-Content-Locale"] = requestedLocale;
            issueContext.Request.QueryString = QueryString.Create("contentLocale", requestedLocale);
        }

        var response = Assert.IsType<JsonHttpResult<ReleasePagePreviewUrlResponse>>(
            await FanSubReleasePageEndpoints.CreateDraftPreviewUrl(
                releaseId,
                pageId,
                issueContext,
                queries,
                files,
                new EphemeralDataProtectionProvider(),
                new ManualTimeProvider(DateTimeOffset.Parse("2026-12-21T19:00:00Z")),
                4));

        Assert.EndsWith("?contentLocale=hu-HU", response.Value!.ImageUrl);
        Assert.True(JsonSchemas.IsValid(
            "fansub-draft-preview-api-1.0.0",
            JsonSerializer.SerializeToNode(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
    }

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan amount) => _now = _now.Add(amount);
    }
}
