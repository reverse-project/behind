using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.FanSub.Database;

public static class FanSubDatabaseExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddFanSubDatabase() =>
            services
                .AddModuleContext<IFanSubContext>()
                .AddScoped<IVersionedCommands<GenreDraft>, GenreCommands>()
                .AddScoped<IVersionedCommands<CatalogAliasDraft>, CatalogAliasCommands>()
                .AddScoped<IFanSubCatalogLinkCommands, FanSubCatalogLinkCommands>()
                .AddScoped<IVersionedCommands<IntellectualPropertyGenreDraft>, IntellectualPropertyGenreCommands>()
                .AddScoped<IVersionedCommands<WorkGenreDraft>, WorkGenreCommands>()
                .AddScoped<IVersionedCommands<IntellectualPropertyDraft>, IntellectualPropertyCommands>()
                .AddScoped<IVersionedCommands<WorkDraft>, WorkCommands>()
                .AddScoped<IVersionedCommands<WorkGroupDraft>, WorkGroupCommands>()
                .AddScoped<WorkUnitCommands>()
                .AddScoped<IVersionedCommands<WorkUnitDraft>>(provider => provider.GetRequiredService<WorkUnitCommands>())
                .AddScoped<IFanSubWorkUnitGroupingCommands>(provider => provider.GetRequiredService<WorkUnitCommands>())
                .AddScoped<IVersionedCommands<WorkRelationshipDraft>, WorkRelationshipCommands>()
                .AddScoped<ReleaseCommands>()
                .AddScoped<IVersionedCommands<ReleaseDraft>>(provider => provider.GetRequiredService<ReleaseCommands>())
                .AddScoped<IFanSubReleaseCommands>(provider => provider.GetRequiredService<ReleaseCommands>())
                .AddScoped<IFanSubReleasePageCommands, ReleasePageCommands>()
                .AddScoped<IFanSubReleaseDeliveryCommands, ReleaseDeliveryCommands>()
                .AddScoped<ReleaseChecklistItemCommands>()
                .AddScoped<IVersionedCommands<ReleaseChecklistItemDraft>>(
                    provider => provider.GetRequiredService<ReleaseChecklistItemCommands>())
                .AddScoped<IVersionedCommands<ReleaseCreditDraft>, ReleaseCreditCommands>()
                .AddScoped<IVersionedCommands<FanSubTeamDraft>, FanSubTeamCommands>()
                .AddScoped<ReleaseTeamMembershipCommands>()
                .AddScoped<IVersionedCommands<ReleaseTeamMembershipDraft>>(
                    provider => provider.GetRequiredService<ReleaseTeamMembershipCommands>())
                .AddScoped<IFanSubWorkTeamAssignmentCommands, WorkTeamAssignmentCommands>()
                .AddScoped<IFanSubWorkTeamAssignmentQueries, FanSubWorkTeamAssignmentQueries>()
                .AddScoped<IFanSubTeamMemberAccountLinkCommands, FanSubTeamMemberAccountLinkCommands>()
                .AddScoped<IFanSubTeamMemberAccountLinkQueries, FanSubTeamMemberAccountLinkQueries>()
                .AddScoped<IFanSubTeamRegistrationCommands, FanSubTeamRegistrationCommands>()
                .AddScoped<IFanSubReleaseSubmissionCommands, FanSubReleaseSubmissionCommands>()
                .AddScoped<IFanSubReleaseCompletionCommands, FanSubReleaseCompletionCommands>()
                .AddScoped<IFanSubGenreQueries, FanSubGenreQueries>()
                .AddScoped<IFanSubCatalogQueries, FanSubCatalogQueries>()
                .AddScoped<IFanSubWorkContributorQueries, FanSubWorkContributorQueries>()
                .AddScoped<IFanSubCatalogLinkQueries, FanSubCatalogLinkQueries>()
                .AddScoped<IFanSubFavourites, FanSubFavourites>()
                .AddScoped<FanSubWorkSubscriptions>()
                .AddScoped<IFanSubProfileQueries, FanSubProfileQueries>()
                .AddScoped<IFanSubTeamRegistrationQueries, FanSubTeamRegistrationQueries>()
                .AddScoped<IFanSubReleaseSubmissionQueries, FanSubReleaseSubmissionQueries>()
                .AddScoped<IFanSubReleasePageQueries, FanSubReleasePageQueries>()
                .AddScoped<IFanSubReleaseDeliveryQueries, FanSubReleaseDeliveryQueries>()
                .AddScoped<IFanSubWikiCommands, FanSubWikiCommands>()
                .AddScoped<IFanSubWikiQueries, FanSubWikiQueries>()
                .AddScoped<IAuditLabelSource, FanSubAuditLabelSource>();
    }
}
