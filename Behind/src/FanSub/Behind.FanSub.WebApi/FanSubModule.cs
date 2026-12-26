using System.Text.Json;
using Behind.Common.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Aggregates;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.ContentLinks;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Profile;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi;

public static class FanSubModule
{
    public static ModuleDescriptor Descriptor { get; } = new(FanSubModuleNames.Key, FanSubModuleNames.ModuleName)
    {
        GrantAreas =
        [
            new ModuleGrantArea(FanSubModuleNames.CatalogManagementArea, ModuleAudience.Everyone),
            new ModuleGrantArea(FanSubModuleNames.TeamManagementArea, ModuleAudience.Everyone),
            new ModuleGrantArea(FanSubModuleNames.TranslationManagementArea, ModuleAudience.Everyone),
            new ModuleGrantArea(FanSubModuleNames.WikiManagementArea, ModuleAudience.Everyone),
            new ModuleGrantArea(
                FanSubModuleNames.TeamRegistrationModerationArea,
                ModuleAudience.Administration,
                [GrantActions.Manage]),
            new ModuleGrantArea(
                FanSubModuleNames.TeamMemberAccountModerationArea,
                ModuleAudience.Administration,
                [GrantActions.Manage]),
            new ModuleGrantArea(
                FanSubModuleNames.ReleaseSubmissionModerationArea,
                ModuleAudience.Administration,
                [GrantActions.Manage])
        ],
        MenuItems =
        [
            new ModuleMenuItem(Guid.Parse("fb83ee4d-e77f-4f5c-bb1f-d1b1a3b54a50"), "Catalog", "#/fansub/catalog", 94),
            new ModuleMenuItem(Guid.Parse("208acb10-16cd-4543-8c9b-ef4256f613ac"), "Translation teams", "#/fansub/teams", 95),
            new ModuleMenuItem(Guid.Parse("4cd64855-b0d1-4cef-91bd-361ea6720580"), "Wiki", "#/fansub/wiki", 95)
        ],
        AdministrationPages =
        [
            new ModuleAdministrationPage("fansub.admin.title", "fa-language", "#/manage/fansub/admin",
                FanSubModuleNames.CatalogWriteGrant),
            new ModuleAdministrationPage("fansub.admin.title", "fa-language", "#/manage/fansub/admin",
                FanSubModuleNames.TeamWriteGrant),
            new ModuleAdministrationPage("fansub.admin.title", "fa-language", "#/manage/fansub/admin",
                FanSubModuleNames.TranslationWriteGrant),
            new ModuleAdministrationPage("fansub.admin.title", "fa-language", "#/manage/fansub/admin",
                FanSubModuleNames.ReleaseSubmissionModerationGrant),
            new ModuleAdministrationPage("fansub.admin.title", "fa-language", "#/manage/fansub/admin",
                FanSubModuleNames.TeamRegistrationModerationGrant),
            new ModuleAdministrationPage("fansub.admin.title", "fa-language", "#/manage/fansub/admin",
                FanSubModuleNames.TeamMemberAccountModerationGrant),
            new ModuleAdministrationPage("fansub.admin.title", "fa-language", "#/manage/fansub/admin",
                FanSubModuleNames.WikiWriteGrant)
        ],
        Routes =
        [
            new ModuleRoute("#/fansub/reader/:releaseId", "modules/fansub/controllers/reader", true),
            new ModuleRoute("#/fansub/catalog", "modules/fansub/controllers/catalogindex", true),
            new ModuleRoute("#/fansub/teams/:teamId/catalog", "modules/fansub/controllers/catalogindex", true),
            new ModuleRoute("#/fansub/teams", "modules/fansub/controllers/teamcatalog", true),
            new ModuleRoute("#/fansub/teams/:teamId", "modules/fansub/controllers/teamprofile", true),
            new ModuleRoute("#/fansub/catalog/:id/works/:workId/volumes/:groupId", "modules/fansub/controllers/catalog", true),
            new ModuleRoute("#/fansub/catalog/:id/works/:workId/:view", "modules/fansub/controllers/catalog", true),
            new ModuleRoute("#/fansub/catalog/:id/works/:workId", "modules/fansub/controllers/catalog", true),
            new ModuleRoute("#/fansub/catalog/:id", "modules/fansub/controllers/catalog", true),
            new ModuleRoute("#/fansub/register-team", "modules/fansub/controllers/teamregistration", true),
            new ModuleRoute("#/fansub/wiki", "modules/fansub/controllers/wiki", true),
            new ModuleRoute("#/fansub/wiki/:id", "modules/fansub/controllers/wiki", true),
            new ModuleRoute("#/manage/fansub/admin", "modules/fansub/controllers/admin"),
            new ModuleRoute("#/manage/fansub/releases", "modules/fansub/controllers/releaseeditor"),
            new ModuleRoute("#/manage/fansub/releases/unit/:unitId", "modules/fansub/controllers/releaseeditor"),
            new ModuleRoute("#/manage/fansub/release-submissions", "modules/fansub/controllers/releasereview"),
            new ModuleRoute("#/manage/fansub/team-registration-requests", "modules/fansub/controllers/registrationreview"),
            new ModuleRoute("#/manage/fansub/team-member-account-links", "modules/fansub/controllers/accountreview"),
            new ModuleRoute("#/manage/fansub/wiki", "modules/fansub/controllers/wikieditor"),
            new ModuleRoute("#/manage/fansub/intellectual-properties", "modules/fansub/controllers/propertymanager"),
            new ModuleRoute("#/manage/fansub/genres", "modules/fansub/controllers/genremanager"),
            new ModuleRoute("#/manage/fansub/teams", "modules/fansub/controllers/teammanager"),
            new ModuleRoute("#/manage/fansub/intellectual-properties/:id/aliases", "modules/fansub/controllers/aliasmanager"),
            new ModuleRoute("#/manage/fansub/intellectual-properties/:id/genres", "modules/fansub/controllers/genreassignmentmanager"),
            new ModuleRoute("#/manage/fansub/intellectual-properties/:id/works", "modules/fansub/controllers/workmanager"),
            new ModuleRoute("#/manage/fansub/intellectual-properties/:id/works/:workId/units", "modules/fansub/controllers/unitmanager"),
            new ModuleRoute("#/manage/fansub/intellectual-properties/:id/works/:workId/relationships", "modules/fansub/controllers/relationshipmanager"),
            new ModuleRoute("#/manage/fansub/intellectual-properties/:id/works/:workId/aliases", "modules/fansub/controllers/aliasmanager"),
            new ModuleRoute("#/manage/fansub/intellectual-properties/:id/works/:workId/genres", "modules/fansub/controllers/genreassignmentmanager"),
            new ModuleRoute("#/manage/fansub/catalog-links", "modules/fansub/controllers/cataloglinks")
        ],
        Widgets =
        [
            new ModuleWidget("fansub.header", "widgets.fansubHeader", "modules/fansub/models/widgets"),
            new ModuleWidget("fansub.releases", "widgets.fansubReleases", "modules/fansub/models/releaseswidget")
        ],
        UserSettings =
        [
            new("fansub.reader.mode", "fansub.reader.profileMode", "single",
            [
                new("single", "fansub.reader.singlePage"),
                new("spread", "fansub.reader.spread")
            ]),
            new("fansub.reader.fit", "fansub.reader.fitSetting", "width",
            [
                new("width", "fansub.reader.fitWidth"),
                new("screen", "fansub.reader.fitScreen")
            ])
        ],
        Frontend = new ModuleFrontend(typeof(FanSubModule).Assembly,
            ["modules/fansub/css/reader.css", "modules/fansub/css/teamcatalog.css", "modules/fansub/css/teammanager.css",
             "modules/fansub/css/interface.css"]),
        ServiceContributions =
        [
            new FanSubContentLinkProvider.Contribution(),
            new FanSubProfileSectionProvider.Contribution(),
            new FanSubFavouriteProfileSectionProvider.Contribution()
        ],
        ConfigurationFiles = ["fansub.json"],
        ConfigurationFields =
        [
            new(
                "fansub.json",
                "FanSub:MaxPageImageBytes",
                JsonSerializer.SerializeToElement(FanSubConfiguration.DefaultMaxPageImageBytes),
                value => value.ValueKind == JsonValueKind.Number
                         && value.TryGetInt64(out var bytes)
                         && bytes is > 0 and <= FanSubConfiguration.MaxRequestBytes),
            new(
                "fansub.json",
                "FanSub:MaxReleaseArchiveBytes",
                JsonSerializer.SerializeToElement(FanSubConfiguration.DefaultMaxReleaseArchiveBytes),
                value => value.ValueKind == JsonValueKind.Number
                         && value.TryGetInt64(out var bytes)
                         && bytes is > 0 and <= FanSubConfiguration.MaxReleaseArchiveBytesLimit),
            new(
                "fansub.json",
                "FanSub:MaxReleaseImportBytes",
                JsonSerializer.SerializeToElement(FanSubConfiguration.DefaultMaxReleaseImportBytes),
                value => value.ValueKind == JsonValueKind.Number
                         && value.TryGetInt64(out var bytes)
                         && bytes is > 0 and <= FanSubConfiguration.MaxRequestBytes),
            new(
                "fansub.json",
                "FanSub:MaxReleaseImportExpandedBytes",
                JsonSerializer.SerializeToElement(FanSubConfiguration.DefaultMaxReleaseImportExpandedBytes),
                value => value.ValueKind == JsonValueKind.Number
                         && value.TryGetInt64(out var bytes)
                         && bytes is > 0 and <= FanSubConfiguration.MaxReleaseImportExpandedBytesLimit),
            new(
                "fansub.json",
                "FanSub:MaxReleaseImportPages",
                JsonSerializer.SerializeToElement(FanSubConfiguration.DefaultMaxReleaseImportPages),
                value => value.ValueKind == JsonValueKind.Number
                         && value.TryGetInt32(out var pages)
                         && pages is > 0 and <= FanSubConfiguration.MaxReleaseImportPagesLimit),
            new(
                "fansub.json",
                "FanSub:MaxDecodedPagePixels",
                JsonSerializer.SerializeToElement(FanSubConfiguration.DefaultMaxDecodedPagePixels),
                value => value.ValueKind == JsonValueKind.Number
                         && value.TryGetInt64(out var pixels)
                         && pixels is > 0 and <= FanSubConfiguration.MaxDecodedPagePixelsLimit)
        ],
        Database = new ModuleDatabase(typeof(IntellectualPropertyConfiguration).Assembly)
        {
            SqliteContext = Some(typeof(FanSubContextSqlite)),
            PostgresContext = Some(typeof(FanSubContextPostgres)),
            ReadOnlyEntities = [nameof(FanSubWorkSubscription)],
            SoftDeletedEntities =
            [
                typeof(IntellectualProperty),
                typeof(Work),
                typeof(WorkGroup),
                typeof(WorkUnit),
                typeof(WorkRelationship),
                typeof(Genre),
                typeof(CatalogAlias),
                typeof(CatalogLink),
                typeof(IntellectualPropertyGenre),
                typeof(WorkGenre),
                typeof(Release),
                typeof(ReleasePage),
                typeof(ReleaseDeliveryItem),
                typeof(ReleaseChecklistItem),
                typeof(ReleaseCredit),
                typeof(FanSubTeam),
                typeof(ReleaseTeamMembership),
                typeof(WorkTeamAssignment),
                typeof(FanSubTeamMemberAccountLink),
                typeof(WikiPage)
            ],
            ContentRestrictedEntities =
            [
                typeof(IntellectualProperty),
                typeof(Work),
                typeof(WorkGroup),
                typeof(WorkUnit),
                typeof(WorkRelationship),
                typeof(Release),
                typeof(ReleasePage),
                typeof(ReleaseDeliveryItem),
                typeof(ReleaseChecklistItem),
                typeof(ReleaseCredit),
                typeof(ReleaseTeamMembership),
                typeof(WorkTeamAssignment),
                typeof(FanSubReleaseSubmission),
                typeof(WikiPage)
            ],
            ContentRestrictionParentProperties =
            [
                "IntellectualPropertyId",
                "WorkId",
                "WorkUnitId",
                "ReleaseId",
                "SourceWorkId",
                "TargetWorkId"
            ],
            ContentLocaleEditPolicies = new Dictionary<string, string>
            {
                [nameof(IntellectualProperty)] = FanSubModuleNames.CatalogWriteGrant,
                [nameof(Work)] = FanSubModuleNames.CatalogWriteGrant,
                [nameof(WorkGroup)] = FanSubModuleNames.CatalogWriteGrant,
                [nameof(WorkUnit)] = FanSubModuleNames.CatalogWriteGrant,
                [nameof(WorkRelationship)] = FanSubModuleNames.CatalogWriteGrant,
                [nameof(Release)] = FanSubModuleNames.TranslationWriteGrant,
                [nameof(ReleasePage)] = FanSubModuleNames.TranslationWriteGrant,
                [nameof(ReleaseDeliveryItem)] = FanSubModuleNames.TranslationWriteGrant,
                [nameof(ReleaseChecklistItem)] = FanSubModuleNames.TranslationWriteGrant,
                [nameof(ReleaseCredit)] = FanSubModuleNames.TranslationWriteGrant,
                [nameof(ReleaseTeamMembership)] = FanSubModuleNames.TranslationWriteGrant,
                [nameof(WorkTeamAssignment)] = FanSubModuleNames.CatalogWriteGrant,
                [nameof(WikiPage)] = FanSubModuleNames.WikiWriteGrant
            }
        }
    };
}
