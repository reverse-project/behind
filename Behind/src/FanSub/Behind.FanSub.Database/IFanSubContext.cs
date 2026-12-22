using Behind.Common.Database.Modules;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.FanSub.Database;

public interface IFanSubContext : IModuleContext
{
    DbSet<IntellectualProperty> IntellectualProperties { get; }

    DbSet<Work> Works { get; }

    DbSet<WorkUnit> WorkUnits { get; }

    DbSet<WorkGroup> WorkGroups => Context.Set<WorkGroup>();

    DbSet<WorkRelationship> WorkRelationships { get; }

    DbSet<Genre> Genres { get; }

    DbSet<CatalogAlias> CatalogAliases { get; }

    DbSet<CatalogLink> CatalogLinks => Context.Set<CatalogLink>();

    DbSet<IntellectualPropertyGenre> IntellectualPropertyGenres { get; }

    DbSet<WorkGenre> WorkGenres { get; }

    DbSet<Release> Releases { get; }

    DbSet<ReleaseArchiveRecord> ReleaseArchiveRecords { get; }

    DbSet<ReleasePage> ReleasePages { get; }

    DbSet<ReleaseDeliveryItem> ReleaseDeliveryItems => Context.Set<ReleaseDeliveryItem>();

    DbSet<ReleaseChecklistItem> ReleaseChecklistItems { get; }

    DbSet<ReleaseCredit> ReleaseCredits { get; }

    DbSet<FanSubTeam> FanSubTeams { get; }

    DbSet<FanSubTeamRegistrationRequest> FanSubTeamRegistrationRequests { get; }

    DbSet<FanSubTeamMemberAccountLink> FanSubTeamMemberAccountLinks { get; }

    DbSet<FanSubReleaseSubmission> FanSubReleaseSubmissions { get; }

    DbSet<ReleaseTeamMembership> ReleaseTeamMemberships { get; }

    DbSet<WorkTeamAssignment> WorkTeamAssignments => Context.Set<WorkTeamAssignment>();

    DbSet<WikiPage> WikiPages => Context.Set<WikiPage>();

}
