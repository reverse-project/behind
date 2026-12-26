using Behind.Core.Database;
using Behind.Core.WebApi.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreWebApi.Endpoints;

public class WidgetEndpointsTests
{
    [Fact]
    public async Task Downloads_SortsGloballyByUploadTimeRatherThanFolderOrder()
    {
        var firstFolder = Guid.NewGuid();
        var secondFolder = Guid.NewGuid();
        var newest = Guid.NewGuid();
        var oldest = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var queries = Substitute.For<IDownloadQueries>();
        queries.Latest(50, default).ReturnsForAnyArgs(new IDownloadQueries.DownloadInfo[]
        {
            new(oldest, firstFolder, "Old", "old.txt", "text/plain", 1, "Ada", Some(now.AddDays(-1))),
            new(newest, secondFolder, "New", "new.txt", "text/plain", 1, "Ada", Some(now))
        });

        var result = Assert.IsType<Ok<DownloadFilesResponse>>(await WidgetEndpoints.LatestDownloads(queries, default));

        Assert.Equal([newest, oldest], result.Value!.Files.Select(file => file.Id));
    }

    [Fact]
    public void Sanitize_RemovesScriptAndUnsafeAttributes()
    {
        var result = Assert.IsType<Ok<WidgetEndpoints.HtmlResponse>>(
            WidgetEndpoints.Sanitize(new("<p onclick=\"alert(1)\">Hello<script>alert(1)</script></p>")));

        Assert.Contains("Hello", result.Value!.Content);
        Assert.DoesNotContain("onclick", result.Value.Content);
        Assert.DoesNotContain("<script", result.Value.Content);
    }

    [Fact]
    public void SanitizeAcceptsEmptyAndMaximumLengthButRejectsLargerInput()
    {
        Assert.Equal("", Assert.IsType<Ok<WidgetEndpoints.HtmlResponse>>(
            WidgetEndpoints.Sanitize(new(null))).Value!.Content);
        var maximum = new string('a', 100000);
        Assert.Equal(maximum, Assert.IsType<Ok<WidgetEndpoints.HtmlResponse>>(
            WidgetEndpoints.Sanitize(new(maximum))).Value!.Content);
        Assert.IsType<BadRequest>(WidgetEndpoints.Sanitize(new(maximum + "a")));
    }

}
