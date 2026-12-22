using System.IO.Compression;
using Behind.FanSub.Common;

namespace Behind.Tests.FanSub;

public sealed class ReleaseArchiveBuilderTests
{
    [Fact]
    public void BuildPreservesPageOrderAndReturnsASeparateManifest()
    {
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var result = ReleaseArchiveBuilder.Build(
            Guid.NewGuid(),
            Guid.NewGuid(),
            3,
            "en-US",
            [
                new ReleaseArchiveInputPage(firstId, "01.png", [1, 2, 3]),
                new ReleaseArchiveInputPage(secondId, "02.png", [4, 5, 6])
            ],
            1024);

        var built = Assert.IsType<ReleaseArchiveBuildResult.Built>(result);
        using var archive = new ZipArchive(new MemoryStream(built.Bytes), ZipArchiveMode.Read);
        Assert.Equal(["01.png", "02.png"], archive.Entries.Select(entry => entry.FullName));
        Assert.Equal(
            [firstId, secondId],
            built.Manifest.Pages.Select(page => page.Id));
        Assert.Equal(["01.png", "02.png"], built.Manifest.Pages.Select(page => page.FileName));
        Assert.Equal(3, built.Manifest.ReleaseVersion);
        Assert.DoesNotContain("manifest", archive.Entries.Select(entry => entry.FullName));
    }

    [Fact]
    public void BuildRejectsUnsafeOrDuplicateFileNames()
    {
        foreach (var fileName in new[] { "../page.png", @"folder\page.png", "CON.txt", "page.png." })
        {
            var result = ReleaseArchiveBuilder.Build(
                Guid.NewGuid(),
                Guid.NewGuid(),
                1,
                "en-US",
                [new ReleaseArchiveInputPage(Guid.NewGuid(), fileName, [1])],
                1024);

            Assert.IsType<ReleaseArchiveBuildResult.InvalidInput>(result);
        }

        var duplicate = ReleaseArchiveBuilder.Build(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            "en-US",
            [
                new ReleaseArchiveInputPage(Guid.NewGuid(), "Page.png", [1]),
                new ReleaseArchiveInputPage(Guid.NewGuid(), "page.PNG", [2])
            ],
            1024);

        Assert.IsType<ReleaseArchiveBuildResult.InvalidInput>(duplicate);
    }

    [Fact]
    public void BuildRejectsAnArchiveThatExceedsItsCallerSuppliedBound()
    {
        var result = ReleaseArchiveBuilder.Build(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            "en-US",
            [new ReleaseArchiveInputPage(Guid.NewGuid(), "page.png", new byte[4096])],
            32);

        Assert.IsType<ReleaseArchiveBuildResult.TooLarge>(result);
    }
}
