using Behind.Common.Modules;

namespace Behind.FanSub.Common;

public static class FanSubModuleNames
{
    public const string Key = "fansub";
    public const string ModuleName = "FanSub";
    public const string CatalogManagementArea = "FanSubCatalogManagement";
    public const string CatalogReadGrant = CatalogManagementArea + "." + GrantActions.Read;
    public const string CatalogWriteGrant = CatalogManagementArea + "." + GrantActions.Write;
    public const string CatalogDeleteGrant = CatalogManagementArea + "." + GrantActions.Delete;
    public const string TeamManagementArea = "FanSubTeamManagement";
    public const string TeamReadGrant = TeamManagementArea + "." + GrantActions.Read;
    public const string TeamWriteGrant = TeamManagementArea + "." + GrantActions.Write;
    public const string TeamDeleteGrant = TeamManagementArea + "." + GrantActions.Delete;
    public const string TranslationManagementArea = "FanSubTranslationManagement";
    public const string TranslationReadGrant = TranslationManagementArea + "." + GrantActions.Read;
    public const string TranslationWriteGrant = TranslationManagementArea + "." + GrantActions.Write;
    public const string TranslationDeleteGrant = TranslationManagementArea + "." + GrantActions.Delete;
    public const string WikiManagementArea = "FanSubWikiManagement";
    public const string WikiReadGrant = WikiManagementArea + "." + GrantActions.Read;
    public const string WikiWriteGrant = WikiManagementArea + "." + GrantActions.Write;
    public const string WikiDeleteGrant = WikiManagementArea + "." + GrantActions.Delete;
    public const string TeamRegistrationModerationArea = "FanSubTeamRegistrationModeration";
    public const string TeamRegistrationModerationGrant = TeamRegistrationModerationArea + "." + GrantActions.Manage;
    public const string TeamMemberAccountModerationArea = "FanSubTeamMemberAccountModeration";
    public const string TeamMemberAccountModerationGrant = TeamMemberAccountModerationArea + "." + GrantActions.Manage;
    public const string ReleaseSubmissionModerationArea = "FanSubReleaseSubmissionModeration";
    public const string ReleaseSubmissionModerationGrant = ReleaseSubmissionModerationArea + "." + GrantActions.Manage;
}
