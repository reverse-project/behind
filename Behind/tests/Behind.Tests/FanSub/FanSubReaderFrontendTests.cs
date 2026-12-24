using System.Diagnostics;
using Behind.FanSub.Common;
using Behind.FanSub.WebApi;
using Microsoft.Extensions.FileProviders;

namespace Behind.Tests.FanSub;

public sealed class FanSubReaderFrontendTests
{
    [Fact]
    public void AccountLinkModerationUsesFanSubAdministrationAndKeepsItsDirectRoute()
    {
        var page = Assert.Single(FanSubModule.Descriptor.AdministrationPages,
            item => item.Grant == FanSubModuleNames.TeamMemberAccountModerationGrant);
        Assert.Equal("#/manage/fansub/admin", page.Href);
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/team-member-account-links" && !route.Open
                     && route.Controller == "modules/fansub/controllers/accountreview");
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/accountreview.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/accountreview.html").Exists);
    }

    [Fact]
    public void RegistrationModerationIsAvailableUnderTeamsInFanSubAdministration()
    {
        var page = Assert.Single(FanSubModule.Descriptor.AdministrationPages,
            item => item.Grant == FanSubModuleNames.TeamRegistrationModerationGrant);
        Assert.Equal("#/manage/fansub/admin", page.Href);
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/team-registration-requests" && !route.Open
                     && route.Controller == "modules/fansub/controllers/registrationreview");
        Assert.DoesNotContain(FanSubModule.Descriptor.AdministrationPages,
            item => item.Href == "#/manage/fansub/team-registration-requests");
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/registrationreview.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/registrationreview.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/models/registrationreview.js").Exists);
    }

    [Fact]
    public void EditorAndModerationAreDiscoverableWithTheirOwnGrants()
    {
        var editor = Assert.Single(FanSubModule.Descriptor.AdministrationPages,
            page => page.Grant == FanSubModuleNames.TranslationWriteGrant);
        var review = Assert.Single(FanSubModule.Descriptor.AdministrationPages,
            page => page.Grant == FanSubModuleNames.ReleaseSubmissionModerationGrant);
        Assert.Equal("#/manage/fansub/admin", editor.Href);
        Assert.Equal(editor.Href, review.Href);
        Assert.Contains(FanSubModule.Descriptor.Routes, route => route.Path == "#/manage/fansub/releases" && !route.Open);
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/releases/unit/:unitId" && !route.Open
                     && route.Controller == "modules/fansub/controllers/releaseeditor");
        Assert.Contains(FanSubModule.Descriptor.Routes, route => route.Path == "#/manage/fansub/release-submissions" && !route.Open);
        Assert.Contains(FanSubModule.Descriptor.Routes, route => route.Path == editor.Href && !route.Open);
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/admin.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/viewmodels/admin.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/views/admin.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/controllers/releaseeditor.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/controllers/releasereview.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/draftpreview.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/models/pagelayout.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/css/interface.css").Exists);
        Assert.True(FanSubModule.Descriptor.Frontend.Match(
            () => false, frontend => frontend.Styles.Contains("modules/fansub/css/interface.css")));
    }

    [Fact]
    public void WikiRoutesAndManagementEntryAreRegistered()
    {
        var editor = Assert.Single(FanSubModule.Descriptor.AdministrationPages,
            page => page.Grant == FanSubModuleNames.WikiWriteGrant);
        Assert.Equal("#/manage/fansub/admin", editor.Href);
        Assert.Contains(FanSubModule.Descriptor.MenuItems, item => item.Url == "#/fansub/wiki");
        Assert.Contains(FanSubModule.Descriptor.Routes, route => route.Path == "#/fansub/wiki" && route.Open);
        Assert.Contains(FanSubModule.Descriptor.Routes, route => route.Path == "#/fansub/wiki/:id" && route.Open);
        Assert.Contains(FanSubModule.Descriptor.Routes, route => route.Path == "#/manage/fansub/wiki" && !route.Open);
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/wiki.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/controllers/wikieditor.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/wikibody.js").Exists);
    }

    [Fact]
    public void IntellectualPropertyManagementIsRegisteredWithCatalogGrant()
    {
        var editor = Assert.Single(FanSubModule.Descriptor.AdministrationPages,
            page => page.Grant == FanSubModuleNames.CatalogWriteGrant);
        Assert.Equal("#/manage/fansub/admin", editor.Href);
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/intellectual-properties" && !route.Open
                     && route.Controller == "modules/fansub/controllers/propertymanager");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/intellectual-properties/:id/works" && !route.Open
                     && route.Controller == "modules/fansub/controllers/workmanager");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/intellectual-properties/:id/works/:workId/units" && !route.Open
                     && route.Controller == "modules/fansub/controllers/unitmanager");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/intellectual-properties/:id/works/:workId/relationships" && !route.Open
                     && route.Controller == "modules/fansub/controllers/relationshipmanager");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/intellectual-properties/:id/aliases" && !route.Open
                     && route.Controller == "modules/fansub/controllers/aliasmanager");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/intellectual-properties/:id/works/:workId/aliases" && !route.Open
                     && route.Controller == "modules/fansub/controllers/aliasmanager");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/intellectual-properties/:id/genres" && !route.Open
                     && route.Controller == "modules/fansub/controllers/genreassignmentmanager");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/intellectual-properties/:id/works/:workId/genres" && !route.Open
                     && route.Controller == "modules/fansub/controllers/genreassignmentmanager");
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/propertymanager.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/propertymanager.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/workmanager.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/unitmanager.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/relationshipmanager.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/aliasmanager.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/controllers/genreassignmentmanager.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/genreassignmentmanager.html").Exists);
    }

    [Fact]
    public void GenreManagementIsRegisteredWithCatalogGrant()
    {
        var editor = Assert.Single(FanSubModule.Descriptor.AdministrationPages,
            page => page.Grant == FanSubModuleNames.CatalogWriteGrant);
        Assert.Equal("#/manage/fansub/admin", editor.Href);
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/genres" && !route.Open
                     && route.Controller == "modules/fansub/controllers/genremanager");
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/genremanager.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/genremanager.html").Exists);
    }

    [Fact]
    public void TeamManagementIsRegisteredWithTeamGrant()
    {
        var editor = Assert.Single(FanSubModule.Descriptor.AdministrationPages,
            page => page.Grant == FanSubModuleNames.TeamWriteGrant);
        Assert.Equal("#/manage/fansub/admin", editor.Href);
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/manage/fansub/teams" && !route.Open
                     && route.Controller == "modules/fansub/controllers/teammanager");
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/teammanager.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/teammanager.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/css/teammanager.css").Exists);
        Assert.True(FanSubModule.Descriptor.Frontend.Match(
            () => false, frontend => frontend.Styles.Contains("modules/fansub/css/teammanager.css")));
    }

    [Fact]
    public void CatalogIndexIsRegisteredBeforeWiki()
    {
        var catalog = Assert.Single(FanSubModule.Descriptor.MenuItems, item => item.Url == "#/fansub/catalog");
        var wiki = Assert.Single(FanSubModule.Descriptor.MenuItems, item => item.Url == "#/fansub/wiki");
        Assert.Equal("Catalog", catalog.Title);
        Assert.True(catalog.Position < wiki.Position);
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/fansub/catalog" && route.Open
                     && route.Controller == "modules/fansub/controllers/catalogindex");
        Assert.Contains(FanSubModule.Descriptor.Routes, route => route.Path == "#/fansub/catalog/:id" && route.Open);
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/fansub/catalog/:id/works/:workId/:view" && route.Open
                     && route.Controller == "modules/fansub/controllers/catalog");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/fansub/catalog/:id/works/:workId/volumes/:groupId" && route.Open
                     && route.Controller == "modules/fansub/controllers/catalog");
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/catalogindex.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/catalogindex.html").Exists);
    }

    [Fact]
    public void PublicTeamProfilesAreLinkedAndEmbedded()
    {
        Assert.Contains(FanSubModule.Descriptor.MenuItems, item => item.Url == "#/fansub/teams");
        Assert.Contains(FanSubModule.Descriptor.Routes,
            route => route.Path == "#/fansub/teams/:teamId" && route.Open
                     && route.Controller == "modules/fansub/controllers/teamprofile");
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        Assert.True(files.GetFileInfo("modules/fansub/controllers/teamprofile.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/teamprofile.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/teamprofile.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/models/teamprofile.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/views/teamprofile.html").Exists);
        Assert.True(FanSubModule.Descriptor.Frontend.Match(
            () => false, frontend => frontend.Styles.Contains("modules/fansub/css/teamcatalog.css")));
    }

    [Fact]
    public void HeaderWidgetAndAuthenticatedImageComponentsAreEmbedded()
    {
        var files = new ManifestEmbeddedFileProvider(typeof(FanSubModule).Assembly, "Frontend");
        var widget = Assert.Single(FanSubModule.Descriptor.Widgets, item => item.Key == "fansub.releases");
        Assert.Equal("modules/fansub/models/releaseswidget", widget.Model);
        Assert.Contains(FanSubModule.Descriptor.Widgets, item => item.Key == "fansub.header");
        Assert.True(files.GetFileInfo("modules/fansub/components/headerwidget.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/headerwidget.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/authenticatedimage.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/authenticatedimage.html").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/models/releaseswidget.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/releasewidget.js").Exists);
        Assert.True(files.GetFileInfo("modules/fansub/components/releasewidget.html").Exists);
    }

    [Theory]
    [InlineData("FanSubReaderFrontend.test.js")]
    [InlineData("FanSubProfileSettingsFrontend.test.js")]
    [InlineData("FanSubFavouritesFrontend.test.js")]
    [InlineData("FanSubEditorIoFrontend.test.js")]
    [InlineData("FanSubDraftPreviewFrontend.test.js")]
    [InlineData("FanSubReleaseEditorFrontend.test.js")]
    [InlineData("FanSubReleaseReviewFrontend.test.js")]
    [InlineData("FanSubEditorModelFrontend.test.js")]
    [InlineData("FanSubEditorTemplatesFrontend.test.js")]
    [InlineData("FanSubWikiFrontend.test.js")]
    [InlineData("FanSubCatalogLinksFrontend.test.js")]
    [InlineData("FanSubCatalogIndexFrontend.test.js")]
    [InlineData("FanSubWidgetsFrontend.test.js")]
    [InlineData("FanSubReleaseArchiveFrontend.test.js")]
    [InlineData("FanSubPropertyManagerFrontend.test.js")]
    [InlineData("FanSubHeaderImageManagerFrontend.test.js")]
    [InlineData("FanSubWorkManagerFrontend.test.js")]
    [InlineData("FanSubUnitManagerFrontend.test.js")]
    [InlineData("FanSubRelationshipManagerFrontend.test.js")]
    [InlineData("FanSubAliasManagerFrontend.test.js")]
    [InlineData("FanSubGenreManagerFrontend.test.js")]
    [InlineData("FanSubGenreAssignmentManagerFrontend.test.js")]
    [InlineData("FanSubTeamManagerFrontend.test.js")]
    [InlineData("FanSubTeamRegistrationFrontend.test.js")]
    [InlineData("FanSubRegistrationReviewFrontend.test.js")]
    [InlineData("FanSubAdminFrontend.test.js")]
    public async Task FanSubFrontendBehaviorIsCorrect(string script)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "FanSub", script));
        start.ArgumentList.Add(Path.GetFullPath(
            Path.Combine(directory.FullName, "../../src/FanSub/Behind.FanSub.WebApi/Frontend")));
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }
}
