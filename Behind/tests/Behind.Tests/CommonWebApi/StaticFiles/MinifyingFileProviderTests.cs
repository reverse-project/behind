using System.Text;
using Behind.Common.WebApi.Infrastructure.StaticFiles;
using Behind.Tests.Helpers;
using Microsoft.Extensions.FileProviders;
using NSubstitute;

namespace Behind.Tests.CommonWebApi.StaticFiles;

public class MinifyingFileProviderTests
{
    private const string Script = "// comment\nvar answer = 40 + 2;\n";

    private static string ReadAll(IFileInfo file)
    {
        using var reader = new StreamReader(file.CreateReadStream(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static MinifyingFileProvider Create(TempFrontendDirectory directory) =>
        new(directory.Provider, ContentMinifiers.Default);

    [Fact]
    public void GetFileInfo_CaseAliasesShareEmbeddedSnapshot()
    {
        var embedded = new ManifestEmbeddedFileProvider(typeof(Behind.Core.WebApi.CoreModule).Assembly, "Frontend");
        var provider = new MinifyingFileProvider(embedded, ContentMinifiers.Default);
        var first = provider.GetFileInfo("models/session.js");
        var second = provider.GetFileInfo("MODELS/SESSION.JS");
        Assert.True(first.Exists);
        Assert.Same(first, second);
    }

    [Fact]
    public void GetFileInfo_WithoutPhysicalPathOrDirectoryListing_ReusesSnapshot()
    {
        var file = Substitute.For<IFileInfo>();
        file.Exists.Returns(true);
        file.Name.Returns("app.js");
        file.Length.Returns(Encoding.UTF8.GetByteCount(Script));
        file.CreateReadStream().Returns(_ => new MemoryStream(Encoding.UTF8.GetBytes(Script)));
        var inner = Substitute.For<IFileProvider>();
        inner.GetFileInfo(Arg.Any<string>()).Returns(file);
        inner.GetDirectoryContents(Arg.Any<string>()).Returns(NotFoundDirectoryContents.Singleton);
        var provider = new MinifyingFileProvider(inner, ContentMinifiers.Default);

        var first = provider.GetFileInfo("unlisted/app.js");
        var second = provider.GetFileInfo("unlisted/app.js");

        Assert.Same(first, second);
        Assert.DoesNotContain("comment", ReadAll(first));
    }

    [Fact]
    public void GetFileInfo_Directory_IsReturnedWithoutMinification()
    {
        var directory = Substitute.For<IFileInfo>();
        directory.Exists.Returns(true);
        directory.IsDirectory.Returns(true);
        var inner = Substitute.For<IFileProvider>();
        inner.GetFileInfo("scripts").Returns(directory);
        var provider = new MinifyingFileProvider(inner, ContentMinifiers.Default);

        Assert.Same(directory, provider.GetFileInfo("scripts"));
        directory.DidNotReceive().CreateReadStream();
    }

    [Fact]
    public void GetFileInfo_Script_ReturnsMinifiedContentWithMatchingLength()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string> { ["app.js"] = Script });

        var file = Create(directory).GetFileInfo("app.js");

        var content = ReadAll(file);
        Assert.True(file.Exists);
        Assert.DoesNotContain("comment", content);
        Assert.Equal(Encoding.UTF8.GetByteCount(content), file.Length);
        Assert.Equal("app.js", file.Name);
    }

    [Fact]
    public void GetFileInfo_AlreadyMinifiedScript_ReturnsOriginal()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string> { ["lib.min.js"] = Script });

        Assert.Equal(Script, ReadAll(Create(directory).GetFileInfo("lib.min.js")));
    }

    [Fact]
    public void GetFileInfo_UnsupportedExtension_ReturnsOriginal()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string> { ["notes.txt"] = "  spaced   text  " });

        Assert.Equal("  spaced   text  ", ReadAll(Create(directory).GetFileInfo("notes.txt")));
    }

    [Fact]
    public void GetFileInfo_InvalidScript_ReturnsOriginal()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string> { ["broken.js"] = "function (" });

        Assert.Equal("function (", ReadAll(Create(directory).GetFileInfo("broken.js")));
    }

    [Fact]
    public void GetFileInfo_MissingFile_DoesNotExist()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string>());

        Assert.False(Create(directory).GetFileInfo("missing.js").Exists);
    }

    [Fact]
    public void GetFileInfo_UnchangedFile_ReturnsCachedInstance()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string> { ["app.js"] = Script });
        var provider = Create(directory);

        Assert.Same(provider.GetFileInfo("app.js"), provider.GetFileInfo("app.js"));
    }

    [Fact]
    public void GetFileInfo_ModifiedFile_IsMinifiedAgain()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string> { ["app.js"] = Script });
        var provider = Create(directory);
        var first = provider.GetFileInfo("app.js");

        directory.Write("app.js", "// other\nvar changed = 1;\n", DateTime.UtcNow.AddMinutes(5));
        var second = provider.GetFileInfo("app.js");

        Assert.NotSame(first, second);
        Assert.Contains("changed", ReadAll(second));
    }

    [Fact]
    public void GetFileInfo_ConcurrentRequests_AllReceiveMinifiedContent()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string> { ["app.js"] = Script });
        var provider = Create(directory);

        var results = Enumerable.Range(0, 32)
            .AsParallel()
            .Select(_ => ReadAll(provider.GetFileInfo("app.js")))
            .ToList();

        Assert.All(results, content => Assert.DoesNotContain("comment", content));
    }

    [Fact]
    public void GetDirectoryContents_DelegatesToInnerProvider()
    {
        using var directory = new TempFrontendDirectory(new Dictionary<string, string> { ["views/a.html"] = "<p>a</p>" });

        var contents = Create(directory).GetDirectoryContents("views");

        Assert.Single(contents);
    }
}
