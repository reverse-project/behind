using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Contact.WebApi;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Postgres;
using Behind.Forum.Common;
using Behind.Forum.Database;
using Behind.Forum.Database.Commands;
using Behind.Forum.Domain;
using Behind.Forum.WebApi;
using Behind.Quotes.WebApi;
using Behind.Sport.WebApi;
using Behind.Web.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Behind.Tests.Forum;

[Trait("Category", "Integration")]
public sealed class ForumPostgresIntegrationTests
{
    [Fact]
    public async Task RelationshipsAndModerationSurviveUpdatesDeletionAndRestoration()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "forum-relations").Build();
        await postgres.StartAsync();
        var catalog = ModuleCatalog.Create([
            ContactModule.Descriptor, QuotesModule.Descriptor, SportModule.Descriptor, ForumModule.Descriptor
        ]).GetOrElse(ModuleCatalog.Empty);
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        WebContextPostgres Context() => new(options, catalog);
        await using (var context = Context())
        {
            await context.Database.EnsureCreatedAsync();
        }
        await using (var versions = new VersioningContextPostgres(
            new DbContextOptionsBuilder<VersioningContextPostgres>()
                .UseNpgsql(postgres.GetConnectionString(), provider =>
                    provider.MigrationsHistoryTable(VersioningContextPostgres.MigrationsHistoryTable)).Options))
        {
            await versions.Database.MigrateAsync();
        }

        var author = Guid.NewGuid();
        var users = Substitute.For<IModuleUsers>();
        users.Find(default!, default).ReturnsForAnyArgs([new IModuleUsers.Profile(author, "Author", None)]);
        var notifications = Substitute.For<IModuleNotifications>();
        Guid category;
        Guid board;
        Guid topic;
        Guid reply;
        await using (var context = Context())
        {
            category = Assert.IsType<VersionedSaveResult.Saved>(await new ForumBoardCategoryCommands(context)
                .Create(new ForumBoardCategory("Category"))).Id.Key;
            board = Assert.IsType<VersionedSaveResult.Saved>(await new ForumBoardCommands(context)
                .Save(null, new ForumBoard("Board", "", ModerationMode.Pre), category)).Id.Key;
            var posts = new ForumPostCommands(context, notifications);
            topic = Assert.IsType<VersionedSaveResult.Saved>(await posts.Create(board, null, author,
                new ForumPost("Topic", "Body", PublicationState.Published))).Id.Key;
            reply = Assert.IsType<VersionedSaveResult.Saved>(await posts.Create(board, topic, author,
                new ForumPost("", "Reply", PublicationState.Pending))).Id.Key;
            Assert.True(await new ForumUserModerationCommands(context, users)
                .Ensure(author, new ForumUserModeration(ModerationMode.Pre)));
        }

        await using (var context = Context())
        {
            var queries = new ForumQueries(context);
            var boardRow = (await queries.Board(board, default)).Match(() => throw new InvalidOperationException(), value => value);
            Assert.Equal(category, boardRow.Entity.CategoryId);
            Assert.Equal("Category", boardRow.Entity.Board.Category.Match(() => throw new InvalidOperationException(), value => value).Name);
            var row = (await queries.Post(reply, default)).Match(() => throw new InvalidOperationException(), value => value);
            Assert.Equal(topic, row.Entity.TopicId);
            Assert.Equal(author, row.Entity.AuthorId);
            Assert.Equal(PublicationState.Pending, row.Entity.Post.State);
            Assert.Equal(ModerationMode.Pre, row.Entity.Post.Board.Moderation);
            Assert.Equal("Category", row.Entity.Post.Board.Category.Match(() => throw new InvalidOperationException(), value => value).Name);
            var relatedTopic = row.Entity.Post.Topic.Match(() => throw new InvalidOperationException(), value => value);
            Assert.Equal("Topic", relatedTopic.Title);
            Assert.Equal("Category", relatedTopic.Board.Category.Match(() => throw new InvalidOperationException(), value => value).Name);
            Assert.Equal(ModerationMode.Pre, (await queries.UserMode(author, default)).Match(() => throw new InvalidOperationException(), value => value));
            Assert.IsType<VersionedSaveResult.Saved>(await new ForumBoardCommands(context)
                .Save(board, boardRow.Entity.Board with { Moderation = ModerationMode.Post }, null));
            Assert.IsType<VersionedSaveResult.Saved>(await new ForumPostCommands(context, notifications)
                .UpdatePost(reply, row.Version, row.Entity.Post with { State = PublicationState.Published }));
            Assert.IsType<VersionedSaveResult.Saved>(await new ForumUserModerationCommands(context, users)
                .Update(author, new ForumUserModeration(ModerationMode.Post)));
        }

        await using (var context = Context())
        {
            Assert.Equal(
                new[]
                {
                    (1L, author, ModerationMode.Pre),
                    (2L, author, ModerationMode.Post)
                },
                await ModerationVersions(context, author));
            var queries = new ForumQueries(context);
            var row = (await queries.PublicPost(reply, default)).Match(() => throw new InvalidOperationException(), value => value);
            Assert.Equal(topic, row.Entity.TopicId);
            Assert.Equal(author, row.Entity.AuthorId);
            Assert.Equal(PublicationState.Published, row.Entity.Post.State);
            Assert.Equal(ModerationMode.Post, row.Entity.Post.Board.Moderation);
            Assert.True(row.Entity.Post.Board.Category.IsNone());
            Assert.True(row.Entity.Post.Topic.Match(() => throw new InvalidOperationException(), value => value).Board.Category.IsNone());
            Assert.Equal(ModerationMode.Post, (await queries.UserMode(author, default)).Match(() => throw new InvalidOperationException(), value => value));
            var boardVersions = await context.ForumBoards.OfKey(board).OrderBy(item => EF.Property<long>(item, VersionedColumns.Version))
                .Select(item => EF.Property<Guid?>(item, "CategoryId")).ToListAsync();
            Assert.Equal(new Guid?[] { category, null }, boardVersions);
            var topicVersions = await context.ForumPosts.OfKey(reply).OrderBy(item => EF.Property<long>(item, VersionedColumns.Version))
                .Select(item => EF.Property<Guid?>(item, "TopicId")).ToListAsync();
            Assert.Equal(new Guid?[] { topic, topic }, topicVersions);
            Assert.True(await new ForumBoardCommands(context).Delete(board));
            var retained = (await queries.Posts(new Flipper(1, 100), board, topic, true, null,
                DeletionState.Active, default)).Items.Single(item => item.Key == reply);
            Assert.Equal(ModerationMode.Post, retained.Entity.Post.Board.Moderation);
            Assert.Equal(ModerationMode.Post,
                retained.Entity.Post.Topic.Match(() => throw new InvalidOperationException(), value => value).Board.Moderation);
            Assert.True((await queries.PublicPost(reply, default)).IsNone());
            Assert.True(await new ForumPostCommands(context, notifications).Delete(reply));
            Assert.True(await new ForumUserModerationCommands(context, users).Delete(author));
        }

        await using (var context = Context())
        {
            var queries = new ForumQueries(context);
            Assert.True((await queries.PublicPost(reply, default)).IsNone());
            Assert.True((await queries.UserMode(author, default)).IsNone());
            var deleted = Assert.Single((await queries.Posts(new Flipper(1, 100), board, topic, true, null,
                DeletionState.Deleted, default)).Items);
            Assert.Equal(topic, deleted.Entity.TopicId);
            Assert.Equal(ModerationMode.Post, deleted.Entity.Post.Board.Moderation);
            using (context.SoftDelete.IncludeDeleted())
            {
                Assert.Equal(
                    new[]
                    {
                        (1L, author, ModerationMode.Pre),
                        (2L, author, ModerationMode.Post)
                    },
                    await ModerationVersions(context, author));
            }
            Assert.True(await new ForumBoardCommands(context).Restore(board));
            Assert.True(await new ForumPostCommands(context, notifications).Restore(reply));
            Assert.True(await new ForumUserModerationCommands(context, users).Restore(author));
        }

        await using (var context = Context())
        {
            var queries = new ForumQueries(context);
            var restored = (await queries.PublicPost(reply, default)).Match(() => throw new InvalidOperationException(), value => value);
            Assert.Equal(topic, restored.Entity.TopicId);
            Assert.Equal(PublicationState.Published, restored.Entity.Post.State);
            Assert.True(restored.Entity.Post.Board.Category.IsNone());
            Assert.Equal(ModerationMode.Post, (await queries.UserMode(author, default)).Match(() => throw new InvalidOperationException(), value => value));
            Assert.Equal(
                new[]
                {
                    (1L, author, ModerationMode.Pre),
                    (2L, author, ModerationMode.Post)
                },
                await ModerationVersions(context, author));
            var topicVersions = await context.ForumPosts.OfKey(reply)
                .OrderBy(item => EF.Property<long>(item, VersionedColumns.Version))
                .Select(item => EF.Property<Guid?>(item, "TopicId"))
                .ToListAsync();
            Assert.Equal(new Guid?[] { topic, topic }, topicVersions);
        }
    }

    private static async Task<(long Version, Guid UserId, ModerationMode Moderation)[]> ModerationVersions(
        WebContextPostgres context,
        Guid userId)
    {
        var rows = await context.ForumUserModerations.OfKey(userId)
            .OrderBy(item => EF.Property<long>(item, VersionedColumns.Version))
            .Select(item => new
            {
                Version = EF.Property<long>(item, VersionedColumns.Version),
                UserId = EF.Property<Guid>(item, "UserId"),
                item.Moderation
            })
            .ToListAsync();
        return rows.Select(item => (item.Version, item.UserId, item.Moderation)).ToArray();
    }
}
