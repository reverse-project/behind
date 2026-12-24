using Behind.Core.Database.Sqlite;
using Behind.Common.Modules;
using Behind.Contact.Database;
using Behind.Contact.Domain;
using Behind.Core.Database;
using Behind.FanSub.Database;
using Behind.FanSub.Domain;
using Behind.Forum.Database;
using Behind.Forum.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sites.BehindDotHu.Database.Sqlite;

public sealed class BehindDotHuContextSqlite(DbContextOptions<BehindDotHuContextSqlite> options, ModuleCatalog modules)
    : AbstractCoreContext(options, modules), IForumContext, IContactContext, IFanSubContext
{
    public DbSet<ForumBoardCategory> ForumBoardCategories => Set<ForumBoardCategory>();

    public DbSet<ForumBoard> ForumBoards => Set<ForumBoard>();

    public DbSet<ForumPost> ForumPosts => Set<ForumPost>();

    public DbSet<ForumUserModeration> ForumUserModerations => Set<ForumUserModeration>();

    public DbSet<ContactForm> ContactForms => Set<ContactForm>();

    public DbSet<ContactRequest> ContactRequests => Set<ContactRequest>();

    public DbSet<IntellectualProperty> IntellectualProperties => Set<IntellectualProperty>();

    public DbSet<Work> Works => Set<Work>();

    public DbSet<WorkUnit> WorkUnits => Set<WorkUnit>();

    public DbSet<WorkRelationship> WorkRelationships => Set<WorkRelationship>();

    public DbSet<Genre> Genres => Set<Genre>();

    public DbSet<CatalogAlias> CatalogAliases => Set<CatalogAlias>();

    public DbSet<IntellectualPropertyGenre> IntellectualPropertyGenres => Set<IntellectualPropertyGenre>();

    public DbSet<WorkGenre> WorkGenres => Set<WorkGenre>();

    public DbSet<Release> Releases => Set<Release>();

    public DbSet<ReleaseArchiveRecord> ReleaseArchiveRecords => Set<ReleaseArchiveRecord>();

    public DbSet<ReleasePage> ReleasePages => Set<ReleasePage>();

    public DbSet<ReleaseChecklistItem> ReleaseChecklistItems => Set<ReleaseChecklistItem>();

    public DbSet<ReleaseCredit> ReleaseCredits => Set<ReleaseCredit>();

    public DbSet<FanSubTeam> FanSubTeams => Set<FanSubTeam>();

    public DbSet<FanSubTeamRegistrationRequest> FanSubTeamRegistrationRequests =>
        Set<FanSubTeamRegistrationRequest>();

    public DbSet<FanSubTeamMemberAccountLink> FanSubTeamMemberAccountLinks =>
        Set<FanSubTeamMemberAccountLink>();

    public DbSet<FanSubReleaseSubmission> FanSubReleaseSubmissions =>
        Set<FanSubReleaseSubmission>();

    public DbSet<ReleaseTeamMembership> ReleaseTeamMemberships => Set<ReleaseTeamMembership>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        if (!Modules.Modules.Any(module => module.Key == "contact"))
        {
            modelBuilder.Ignore<ContactForm>();
            modelBuilder.Ignore<ContactRequest>();
        }
        if (!Modules.Modules.Any(module => module.Key == "forum"))
        {
            modelBuilder.Ignore<ForumBoardCategory>();
            modelBuilder.Ignore<ForumBoard>();
            modelBuilder.Ignore<ForumPost>();
            modelBuilder.Ignore<ForumUserModeration>();
        }
        if (!Modules.Modules.Any(module => module.Key == "fansub"))
        {
            modelBuilder.Ignore<IntellectualProperty>();
            modelBuilder.Ignore<Work>();
            modelBuilder.Ignore<WorkGroup>();
            modelBuilder.Ignore<WorkUnit>();
            modelBuilder.Ignore<WorkRelationship>();
            modelBuilder.Ignore<Genre>();
            modelBuilder.Ignore<CatalogAlias>();
            modelBuilder.Ignore<CatalogLink>();
            modelBuilder.Ignore<IntellectualPropertyGenre>();
            modelBuilder.Ignore<WorkGenre>();
            modelBuilder.Ignore<Release>();
            modelBuilder.Ignore<ReleaseArchiveRecord>();
            modelBuilder.Ignore<ReleasePage>();
            modelBuilder.Ignore<ReleaseDeliveryItem>();
            modelBuilder.Ignore<ReleaseChecklistItem>();
            modelBuilder.Ignore<ReleaseCredit>();
            modelBuilder.Ignore<FanSubTeam>();
            modelBuilder.Ignore<FanSubTeamRegistrationRequest>();
            modelBuilder.Ignore<FanSubTeamMemberAccountLink>();
            modelBuilder.Ignore<FanSubReleaseSubmission>();
            modelBuilder.Ignore<ReleaseTeamMembership>();
            modelBuilder.Ignore<WorkTeamAssignment>();
            modelBuilder.Ignore<WikiPage>();
        }
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplySqliteCoreProviderConventions();
    }
}
