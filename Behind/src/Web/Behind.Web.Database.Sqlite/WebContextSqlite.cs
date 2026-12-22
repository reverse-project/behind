using Behind.Core.Database.Sqlite;
using Behind.Common.Modules;
using Behind.Contact.Database;
using Behind.Contact.Domain;
using Behind.Core.Database;
using Behind.FanSub.Database;
using Behind.FanSub.Domain;
using Behind.Forum.Database;
using Behind.Forum.Domain;
using Behind.Quotes.Database;
using Behind.Quotes.Domain;
using Behind.Sport.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Web.Database.Sqlite;

public sealed class WebContextSqlite(DbContextOptions<WebContextSqlite> options, ModuleCatalog modules)
    : AbstractCoreContext(options, modules), IQuotesContext, ISportContext, IForumContext, IContactContext, IFanSubContext
{
    public DbSet<ForumBoardCategory> ForumBoardCategories => Set<ForumBoardCategory>();

    public DbSet<ForumBoard> ForumBoards => Set<ForumBoard>();

    public DbSet<ForumPost> ForumPosts => Set<ForumPost>();

    public DbSet<ForumUserModeration> ForumUserModerations => Set<ForumUserModeration>();

    public DbSet<ContactForm> ContactForms => Set<ContactForm>();

    public DbSet<ContactRequest> ContactRequests => Set<ContactRequest>();

    public DbSet<Quote> Quotes => Set<Quote>();

    public DbSet<Discipline> Disciplines => Set<Discipline>();

    public DbSet<Position> Positions => Set<Position>();

    public DbSet<StatType> StatTypes => Set<StatType>();

    public DbSet<Season> Seasons => Set<Season>();

    public DbSet<Team> Teams => Set<Team>();

    public DbSet<Player> Players => Set<Player>();

    public DbSet<PlayerSeason> PlayerSeasons => Set<PlayerSeason>();

    public DbSet<Stat> Stats => Set<Stat>();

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
        if (!Modules.Modules.Any(module => module.Key == "fansub"))
        {
            modelBuilder.Ignore<IntellectualProperty>();
            modelBuilder.Ignore<Work>();
            modelBuilder.Ignore<WorkUnit>();
            modelBuilder.Ignore<WorkRelationship>();
            modelBuilder.Ignore<Genre>();
            modelBuilder.Ignore<CatalogAlias>();
            modelBuilder.Ignore<IntellectualPropertyGenre>();
            modelBuilder.Ignore<WorkGenre>();
            modelBuilder.Ignore<Release>();
            modelBuilder.Ignore<ReleaseArchiveRecord>();
            modelBuilder.Ignore<ReleasePage>();
            modelBuilder.Ignore<ReleaseChecklistItem>();
            modelBuilder.Ignore<ReleaseCredit>();
            modelBuilder.Ignore<FanSubTeam>();
            modelBuilder.Ignore<FanSubTeamRegistrationRequest>();
            modelBuilder.Ignore<FanSubTeamMemberAccountLink>();
            modelBuilder.Ignore<FanSubReleaseSubmission>();
            modelBuilder.Ignore<ReleaseTeamMembership>();
        }
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplySqliteCoreProviderConventions();
    }
}
