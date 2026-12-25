using Behind.Common.Database.Modules;
using Behind.Common;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Core.Database;
using Behind.Forum.Common;
using Behind.Forum.Database;
using Behind.Forum.Database.Commands;
using Behind.Forum.Domain;
using Behind.Forum.WebApi;
using Behind.Forum.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Forum;

public sealed class ForumTests : IDisposable
{
    private readonly SportTestBed _bed = new();
    private readonly Guid _author = Guid.NewGuid();

    public void Dispose() => _bed.Dispose();

    [Fact]
    public async Task PostLocaleEditingRequiresReadAccessAndAuthorOrModerator()
    {
        var board = await Board();
        var post = await Post(board);
        await using var context = _bed.Read();
        var identity = Substitute.For<IModuleIdentity>();
        var authorization = Substitute.For<IAuthorizationService>();
        var http = new DefaultHttpContext();
        var permission = new ForumPostLocalePermission(identity, new ForumQueries(context), authorization);
        identity.UserId(http).Returns(None);
        Assert.False(await permission.CanEdit(http, post));
        identity.UserId(http).Returns(Some(_author));
        authorization.AuthorizeAsync(http.User, null, ForumNames.Read).Returns(AuthorizationResult.Failed());
        Assert.False(await permission.CanEdit(http, post));
        authorization.AuthorizeAsync(http.User, null, ForumNames.Read).Returns(AuthorizationResult.Success());
        Assert.False(await permission.CanEdit(http, Guid.NewGuid()));
        Assert.True(await permission.CanEdit(http, post));
        identity.UserId(http).Returns(Some(Guid.NewGuid()));
        authorization.AuthorizeAsync(http.User, null, ForumNames.Moderate).Returns(AuthorizationResult.Failed());
        Assert.False(await permission.CanEdit(http, post));
        authorization.AuthorizeAsync(http.User, null, ForumNames.Moderate).Returns(AuthorizationResult.Success());
        Assert.True(await permission.CanEdit(http, post));
    }

    [Fact]
    public async Task SaveRuleChecksConfigurationAndInputBeforeCreatingOrUpdating()
    {
        var commands = Substitute.For<IVersionedCommands<ForumUserModeration>>();
        var settings = Substitute.For<IOptionsMonitor<ForumSettings>>();
        var http = new DefaultHttpContext();
        var user = Guid.NewGuid();
        settings.CurrentValue.Returns(new ForumSettings { AllowUserOverrides = false });
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ForumEndpoints.SaveRule(new UserRuleRequest(user, ModerationMode.Pre), http, commands, settings)).StatusCode);
        settings.CurrentValue.Returns(new ForumSettings { AllowUserOverrides = true });
        Assert.IsType<BadRequest>(await ForumEndpoints.SaveRule(
            new UserRuleRequest(Guid.Empty, ModerationMode.Pre), http, commands, settings));
        Assert.IsType<BadRequest>(await ForumEndpoints.SaveRule(
            new UserRuleRequest(user, (ModerationMode)999), http, commands, settings));
        commands.Ensure(user, Arg.Any<ForumUserModeration>(), http.RequestAborted).Returns(true, false);
        commands.Update(user, Arg.Any<ForumUserModeration>(), http.RequestAborted)
            .Returns(new VersionedSaveResult.VersionConflict());
        Assert.IsType<Ok>(await ForumEndpoints.SaveRule(new UserRuleRequest(user, ModerationMode.Pre), http, commands, settings));
        Assert.IsType<Conflict<VersionedConflictResponse>>(
            await ForumEndpoints.SaveRule(new UserRuleRequest(user, ModerationMode.Pre), http, commands, settings));
        await commands.Received(1).Update(user, new ForumUserModeration(ModerationMode.Pre), http.RequestAborted);
    }

    [Fact]
    public async Task BoardAndPostDraftsRejectInvalidFieldsAndUnknownParents()
    {
        await using var context = _bed.Write();
        var boards = new ForumBoardCommands(context);
        ForumBoard[] invalidBoards =
        [
            new("", "", null),
            new(new string('x', 201), "", null),
            new("Name", new string('x', 2001), null),
            new("Name", "", (ModerationMode)999)
        ];
        foreach (var draft in invalidBoards)
        {
            Assert.Equal("invalid", Assert.IsType<VersionedSaveResult.Rejected>(await boards.Create(draft)).Reason);
        }
        Assert.Equal("unknownCategory", Assert.IsType<VersionedSaveResult.Rejected>(
            await boards.Save(null, new ForumBoard("Name", "", null), Guid.NewGuid())).Reason);
        var board = Assert.IsType<VersionedSaveResult.Saved>(
            await new ForumBoardCommands(context).Create(new ForumBoard("Board", "", null)));
        var posts = new ForumPostCommands(context, Substitute.For<IModuleNotifications>());
        ForumPost[] invalidPosts =
        [
            new("Title", "", PublicationState.Pending),
            new("Title", new string('x', 20001), PublicationState.Pending),
            new(new string('x', 201), "Body", PublicationState.Pending),
            new("", "Body", PublicationState.Pending),
            new("Title", "Body", (PublicationState)999)
        ];
        foreach (var draft in invalidPosts)
        {
            Assert.Equal("invalid", Assert.IsType<VersionedSaveResult.Rejected>(
                await posts.Create(board.Id.Key, null, _author, draft)).Reason);
        }
        Assert.Equal("unknownBoard", Assert.IsType<VersionedSaveResult.Rejected>(
            await posts.Create(Guid.NewGuid(), null, _author, new ForumPost("Title", "Body", PublicationState.Pending))).Reason);
        Assert.Equal("unknownTopic", Assert.IsType<VersionedSaveResult.Rejected>(
            await posts.Create(board.Id.Key, Guid.NewGuid(), _author, new ForumPost("", "Body", PublicationState.Pending))).Reason);
    }

    private async Task<Guid> Board(ModerationMode? mode = null)
    {
        await using var context = _bed.Write();
        return Assert.IsType<VersionedSaveResult.Saved>(
            await new ForumBoardCommands(context).Create(new ForumBoard("General", "Discussion", mode))).Id.Key;
    }

    private async Task<Guid> Post(Guid board, Guid? topic = null, PublicationState state = PublicationState.Published)
    {
        await using var context = _bed.Write();
        return Assert.IsType<VersionedSaveResult.Saved>(
            await new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>())
                .Create(board, topic, _author, new ForumPost("Topic", "Message", state))).Id.Key;
    }

    private async Task<IReadOnlyList<Keyed<ForumPostRow>>> PublicPosts(Guid board, Guid? topic = null)
    {
        await using var context = _bed.Read();
        return (await new ForumQueries(context).Posts(new Flipper(1, 100), board, topic.ToOption(), false, None,
            DeletionState.Active, default)).Items;
    }

    private static IModuleUsers Users(Guid id)
    {
        var users = Substitute.For<IModuleUsers>();
        users.Find(default!, default).ReturnsForAnyArgs(new[] { new IModuleUsers.Profile(id, "Ada", None) });
        return users;
    }

    [Fact]
    public async Task SaveTopicLinks_CoversInvalidMissingAndPublishedTopicBranches()
    {
        await using var read = _bed.Read();
        var queries = new ForumQueries(read);
        var http = new DefaultHttpContext();
        var links = Substitute.For<IContentLinks>();
        links.Replace(
                Arg.Any<ContentLinkOwner>(),
                Arg.Any<IReadOnlyCollection<ContentLinkTarget>>(),
                Arg.Any<CancellationToken>())
            .Returns(true);

        Assert.IsType<BadRequest>(await ForumEndpoints.SaveTopicLinks(
            Guid.NewGuid(),
            new SaveTopicLinksRequest(null),
            http,
            queries,
            links));
        Assert.IsType<BadRequest>(await ForumEndpoints.SaveTopicLinks(
            Guid.NewGuid(),
            new SaveTopicLinksRequest(
                Enumerable.Range(0, ContentLinkLimits.MaxLinksPerOwner + 1)
                    .Select(_ => new ContentLinkTarget("core", "target", Guid.NewGuid()))
                    .ToArray()),
            http,
            queries,
            links));
        Assert.IsType<NotFound>(await ForumEndpoints.SaveTopicLinks(
            Guid.NewGuid(),
            new SaveTopicLinksRequest([]),
            http,
            queries,
            links));

        var board = await Board();
        var topic = await Post(board);
        var reply = await Post(board, topic);
        Assert.IsType<NotFound>(await ForumEndpoints.SaveTopicLinks(
            reply,
            new SaveTopicLinksRequest([]),
            http,
            queries,
            links));

        Assert.IsType<NoContent>(await ForumEndpoints.SaveTopicLinks(
            topic,
            new SaveTopicLinksRequest([]),
            http,
            queries,
            links));

        links.Replace(
                Arg.Any<ContentLinkOwner>(),
                Arg.Any<IReadOnlyCollection<ContentLinkTarget>>(),
                Arg.Any<CancellationToken>())
            .Returns(false);
        Assert.IsType<Conflict>(await ForumEndpoints.SaveTopicLinks(
            topic,
            new SaveTopicLinksRequest([]),
            http,
            queries,
            links));
    }

    [Theory]
    [InlineData(ModerationMode.Post, false, false, null, null, PublicationState.Published)]
    [InlineData(ModerationMode.Pre, false, false, ModerationMode.Post, ModerationMode.Post, PublicationState.Pending)]
    [InlineData(ModerationMode.Post, true, false, ModerationMode.Pre, ModerationMode.Post, PublicationState.Pending)]
    [InlineData(ModerationMode.Post, false, true, ModerationMode.Post, ModerationMode.Pre, PublicationState.Pending)]
    [InlineData(ModerationMode.Pre, true, true, ModerationMode.Pre, ModerationMode.Post, PublicationState.Published)]
    [InlineData(ModerationMode.Post, true, true, null, null, PublicationState.Published)]
    public void Moderation_UsesEnabledUserThenBoardThenGlobal(
        ModerationMode global, bool boards, bool users, ModerationMode? board, ModerationMode? user, PublicationState expected)
    {
        var settings = new ForumSettings { Moderation = global, AllowBoardOverrides = boards, AllowUserOverrides = users };

        Assert.Equal(expected, settings.InitialState(board.ToOption(), user.ToOption()));
    }

    [Fact]
    public async Task ManagementPostList_FiltersTopicOnlyWhenSpecified()
    {
        var board = await Board();
        var firstTopic = await Post(board);
        var firstReply = await Post(board, firstTopic);
        var secondTopic = await Post(board);
        await Post(board, secondTopic);

        await using var read = _bed.Read();
        var queries = new ForumQueries(read);
        var withoutTopic = await queries.Posts(new Flipper(1, 100), None, None, true, None,
            DeletionState.Active, default);
        Assert.Equal(4, withoutTopic.Items.Count);

        var withTopic = await queries.Posts(new Flipper(1, 100), None, ((Guid?)firstTopic).ToOption(), true, None,
            DeletionState.Active, default);
        Assert.Equal(firstReply, Assert.Single(withTopic.Items).Key);
    }

    [Fact]
    public async Task PublicList_ExcludesPendingRejectedAndPreviousPublishedVersions()
    {
        var board = await Board();
        var published = await Post(board);
        await Post(board, state: PublicationState.Pending);
        await Post(board, state: PublicationState.Rejected);
        Assert.Equal(published, Assert.Single(await PublicPosts(board)).Key);

        await using (var context = _bed.Write())
        {
            var old = (await new ForumQueries(context).Post(published, default))
                .Match(() => throw new InvalidOperationException(), value => value);
            var result = await new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>())
                .UpdatePost(published, old.Version, old.Entity.Post with { State = PublicationState.Rejected });
            Assert.Equal(2, Assert.IsType<VersionedSaveResult.Saved>(result).Id.Version);
        }

        Assert.Empty(await PublicPosts(board));
    }

    [Fact]
    public async Task PendingPost_IsPublishedOnlyAfterReview()
    {
        var board = await Board();
        var post = await Post(board, state: PublicationState.Pending);
        Assert.Empty(await PublicPosts(board));
        await using (var context = _bed.Write())
        {
            var result = await ForumEndpoints.Review(post,
                new ReviewRequest(PublicationState.Published),
                new DefaultHttpContext(), new ForumQueries(context), new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>()));
            Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(result);
        }

        Assert.Equal(post, Assert.Single(await PublicPosts(board)).Key);
    }

    [Fact]
    public async Task RejectedOrDeletedTopic_HidesAllReplies()
    {
        var board = await Board();
        var topic = await Post(board);
        await Post(board, topic);
        Assert.Single(await PublicPosts(board, topic));
        await using (var context = _bed.Write())
        {
            var old = (await new ForumQueries(context).Post(topic, default))
                .Match(() => throw new InvalidOperationException(), value => value);
            await new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>())
                .UpdatePost(topic, old.Version, old.Entity.Post with { State = PublicationState.Rejected });
        }

        Assert.Empty(await PublicPosts(board, topic));
        await using var read = _bed.Read();
        Assert.IsType<NotFound>(await ForumEndpoints.GetPost(topic, new DefaultHttpContext(),
            new ForumQueries(read), Users(_author)));
    }

    [Fact]
    public async Task PostEndpointsRejectMissingIdentityResourcesAndInvalidReviews()
    {
        await using var context = _bed.Write();
        var http = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        var queries = new ForumQueries(context);
        var commands = new ForumPostCommands(context, Substitute.For<IModuleNotifications>());
        var settings = Substitute.For<IOptionsMonitor<ForumSettings>>();
        settings.CurrentValue.Returns(new ForumSettings());
        var authorization = new FakeAuthorizationService();
        var missing = Guid.NewGuid();
        var request = new PostRequest(missing, null, "Title", "Body");

        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await ForumEndpoints.UpdatePost(
            missing, request, http, queries, commands, identity, authorization));
        Assert.IsType<UnauthorizedHttpResult>(await ForumEndpoints.DeletePost(
            missing, http, queries, commands, identity, authorization));
        identity.UserId(http).Returns(Some(_author));
        Assert.IsType<NotFound>(await ForumEndpoints.CreatePost(request, http, identity, queries, commands, settings));
        Assert.IsType<NotFound>(await ForumEndpoints.UpdatePost(
            missing, request, http, queries, commands, identity, authorization));
        Assert.IsType<NotFound>(await ForumEndpoints.DeletePost(missing, http, queries, commands, identity, authorization));
        Assert.IsType<NotFound>(await ForumEndpoints.GetPost(missing, http, queries, Users(_author)));
        Assert.IsType<BadRequest>(await ForumEndpoints.Review(
            missing, new ReviewRequest((PublicationState)999), http, queries, commands));
        Assert.IsType<NotFound>(await ForumEndpoints.Review(
            missing, new ReviewRequest(PublicationState.Published), http, queries, commands));
    }

    [Fact]
    public async Task GetReplyHidesItWhenItsTopicIsRejectedOrDeleted()
    {
        var board = await Board();
        var topic = await Post(board);
        var reply = await Post(board, topic);
        await using var context = _bed.Write();
        var queries = new ForumQueries(context);
        var commands = new ForumPostCommands(context, Substitute.For<IModuleNotifications>());
        var http = new DefaultHttpContext();
        var original = (await queries.Post(topic, default)).Match(
            () => throw new InvalidOperationException(), value => value);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.UpdatePost(
            topic, original.Version, original.Entity.Post with { State = PublicationState.Rejected }));
        Assert.IsType<NotFound>(await ForumEndpoints.GetPost(reply, http, queries, Users(_author)));
        Assert.True(await commands.Delete(topic));
        Assert.IsType<NotFound>(await ForumEndpoints.GetPost(reply, http, queries, Users(_author)));
    }

    [Fact]
    public async Task CategoryEndpointsCreateUpdateAndDeleteAnUnassignedCategory()
    {
        await using var context = _bed.Write();
        var commands = new ForumBoardCategoryCommands(context);
        var http = new DefaultHttpContext();
        var created = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(await ForumEndpoints.SaveCategory(
            new BoardCategoryRequest("Announcements"), http, commands));
        var id = created.Value!.Id;
        var updated = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(await ForumEndpoints.SaveCategory(
            new BoardCategoryRequest("News"), http, commands, id));
        Assert.Equal(id, updated.Value!.Id);
        Assert.Equal(2, updated.Value.Version);
        var queries = new ForumQueries(context);
        Assert.Equal("News", Assert.Single(await queries.ActiveCategories(default)).Entity.Name);
        Assert.IsType<NoContent>(await ForumEndpoints.DeleteCategory(id, http, queries, commands));
        Assert.Empty(await queries.ActiveCategories(default));
    }

    [Fact]
    public async Task Replies_RequireAnExistingPublishedTopicInTheSameBoard()
    {
        var board = await Board();
        var otherBoard = await Board();
        var pending = await Post(board, state: PublicationState.Pending);
        var otherTopic = await Post(otherBoard);
        await using var context = _bed.Write();
        var commands = new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());

        foreach (var topic in new[] { pending, otherTopic, Guid.NewGuid() })
        {
            var result = await commands.Create(board, topic, _author, new ForumPost("", "Reply", PublicationState.Published));
            Assert.Equal("unknownTopic", Assert.IsType<VersionedSaveResult.Rejected>(result).Reason);
        }
    }

    [Fact]
    public async Task BoardDeletion_HidesPosts_RestoreBringsThemBack_HardDeleteRefusesReferences()
    {
        var board = await Board();
        await Post(board);
        await using (var context = _bed.Write())
        {
            Assert.True(await new ForumBoardCommands(context).Delete(board));
        }

        Assert.Empty(await PublicPosts(board));
        await using (var context = _bed.Write())
        {
            var commands = new ForumBoardCommands(context);
            Assert.Equal(HardDeleteResult.Rejected, await commands.HardDelete(board));
            Assert.True(await commands.Restore(board));
        }

        Assert.Single(await PublicPosts(board));
    }

    [Fact]
    public async Task BoardCategories_CanBeAssignedAndCannotBeDeletedWhileReferenced()
    {
        Guid category;
        await using (var context = _bed.Write())
        {
            var created = Assert.IsType<VersionedSaveResult.Saved>(
                await new ForumBoardCategoryCommands(context).Create(new ForumBoardCategory("Announcements")));
            category = created.Id.Key;
            var duplicate = await new ForumBoardCategoryCommands(context)
                .Create(new ForumBoardCategory("Announcements"));
            Assert.Equal("nameTaken", Assert.IsType<VersionedSaveResult.Rejected>(duplicate).Reason);
            var invalidBoard = await new ForumBoardCommands(context)
                .Save(null, new ForumBoard("Invalid", "", null), Guid.NewGuid());
            Assert.Equal("unknownCategory", Assert.IsType<VersionedSaveResult.Rejected>(invalidBoard).Reason);

            var board = await new ForumBoardCommands(context)
                .Save(null, new ForumBoard("News", "Latest news", null), category);
            Assert.IsType<VersionedSaveResult.Saved>(board);
            Assert.False(await new ForumBoardCategoryCommands(context).Delete(category));
            var deletion = await ForumEndpoints.DeleteCategory(
                category, new DefaultHttpContext(), new ForumQueries(context),
                new ForumBoardCategoryCommands(context));
            Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(deletion).StatusCode);
        }

        await using (var context = _bed.Read())
        {
            var queries = new ForumQueries(context);
            var categories = await queries.ActiveCategories(default);
            Assert.Equal(category, Assert.Single(categories).Key);
            var categoryResponse = Assert.IsType<Ok<BoardCategoryResponse[]>>(
                await ForumEndpoints.Categories(queries, default));
            Assert.Equal(category, Assert.Single(categoryResponse.Value!).Key);
            var boards = await queries.Boards(new Flipper(1, 100), DeletionState.Active, default);
            Assert.Equal(category, Assert.Single(boards.Items).Entity.CategoryId);
            var source = new ForumAuditLabelSource(context, Users(_author));
            var labels = await context.ResolveAuditLabelsAsync([category], [source]);
            Assert.Equal("Announcements", labels.Label(category.ToString()));
        }

        await using (var context = _bed.Write())
        {
            var board = await new ForumQueries(context).Boards(new Flipper(1, 100), DeletionState.Active, default);
            var commands = new ForumBoardCommands(context);
            Assert.IsType<VersionedSaveResult.Saved>(
                await commands.Save(board.Items[0].Key, board.Items[0].Entity.Board, null));
            var categoryCommands = new ForumBoardCategoryCommands(context);
            Assert.True(await categoryCommands.Delete(category));
            Assert.True(await categoryCommands.Restore(category));
            Assert.True(await categoryCommands.Delete(category));
            Assert.Equal(HardDeleteResult.Deleted, await categoryCommands.HardDelete(category));
        }
    }

    [Fact]
    public async Task PostQueries_HydrateLatestBoardCategoryAndTopic()
    {
        Guid category;
        Guid board;
        await using (var context = _bed.Write())
        {
            category = Assert.IsType<VersionedSaveResult.Saved>(await new ForumBoardCategoryCommands(context)
                .Create(new ForumBoardCategory("Original"))).Id.Key;
            board = Assert.IsType<VersionedSaveResult.Saved>(await new ForumBoardCommands(context)
                .Save(null, new ForumBoard("Board", "", null), category)).Id.Key;
        }

        var topic = await Post(board);
        var reply = await Post(board, topic);
        await using (var context = _bed.Write())
        {
            Assert.IsType<VersionedSaveResult.Saved>(await new ForumBoardCategoryCommands(context)
                .Update(category, new ForumBoardCategory("Updated")));
            var old = (await new ForumQueries(context).Post(topic, default)).Match(() => throw new InvalidOperationException(), value => value);
            Assert.IsType<VersionedSaveResult.Saved>(await new ForumPostCommands(context, Substitute.For<IModuleNotifications>())
                .UpdatePost(topic, old.Version, old.Entity.Post with { Title = "Updated topic" }));
        }

        await using var read = _bed.Read();
        var queries = new ForumQueries(read);
        var row = (await queries.Post(reply, default)).Match(() => throw new InvalidOperationException(), value => value).Entity;
        Assert.Equal(board, row.BoardId);
        Assert.Equal(topic, row.TopicId);
        Assert.Equal("Updated", row.Post.Board.Category.Match(() => throw new InvalidOperationException(), value => value).Name);
        var hydratedTopic = row.Post.Topic.Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal("Updated topic", hydratedTopic.Title);
        Assert.Equal("Board", hydratedTopic.Board.Name);
        Assert.Equal("Updated", hydratedTopic.Board.Category.Match(() => throw new InvalidOperationException(), value => value).Name);
        var listed = Assert.Single((await queries.Posts(new Flipper(1, 100), board, topic, false, null,
            DeletionState.Active, default)).Items);
        Assert.Equal("Updated", listed.Entity.Post.Board.Category.Match(() => throw new InvalidOperationException(), value => value).Name);
    }

    [Fact]
    public async Task Posts_SupportDeleteRestoreAndHardDelete_WithAuditLabels()
    {
        var board = await Board();
        var post = await Post(board);
        await using (var context = _bed.Write())
        {
            var commands = new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
            Assert.True(await commands.Delete(post));
        }

        Assert.Empty(await PublicPosts(board));
        await using (var context = _bed.Write())
        {
            var commands = new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
            Assert.True(await commands.Restore(post));
        }

        Assert.Single(await PublicPosts(board));
        await using (var context = _bed.Write())
        {
            var source = new ForumAuditLabelSource(context, Users(_author));
            var labels = await context.ResolveAuditLabelsAsync([board, post], [source]);
            Assert.Equal("General", labels.Label(board.ToString()));
            Assert.Equal("Topic", labels.Label(post.ToString()));
            var commands = new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>());
            await commands.Delete(post);
            Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(post));
        }

        Assert.Empty(await PublicPosts(board));
    }

    [Fact]
    public async Task CreatePost_UsesSessionIdentityAndCurrentOverrideSettings()
    {
        var board = await Board(ModerationMode.Pre);
        await using var context = _bed.Write();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(_author));
        var settings = Substitute.For<IOptionsMonitor<ForumSettings>>();
        settings.CurrentValue.Returns(new ForumSettings { AllowBoardOverrides = true });
        var http = new DefaultHttpContext();
        var result = await ForumEndpoints.CreatePost(
            new PostRequest(board, null, "Title", "Body"), http, identity,
            new ForumQueries(context), new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>()), settings);

        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var created = await context.ForumPosts
            .Select(post => new { AuthorId = EF.Property<Guid>(post, "AuthorId"), post.State })
            .SingleAsync();
        Assert.Equal(_author, created.AuthorId);
        Assert.Equal(PublicationState.Pending, created.State);
        Assert.Empty(await PublicPosts(board));
    }

    [Fact]
    public async Task CreatePost_RequiresTopicTitleAndIgnoresReplyTitle()
    {
        var board = await Board();
        var topic = await Post(board);
        await using var context = _bed.Write();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(_author));
        var settings = Substitute.For<IOptionsMonitor<ForumSettings>>();
        settings.CurrentValue.Returns(new ForumSettings());
        var http = new DefaultHttpContext();
        var queries = new ForumQueries(context);
        var commands = new ForumPostCommands(context, Substitute.For<IModuleNotifications>());

        var rejected = await ForumEndpoints.CreatePost(
            new PostRequest(board, null, null, "Body"), http, identity, queries, commands, settings);
        Assert.Equal("invalid", Assert.IsType<Conflict<VersionedConflictResponse>>(rejected).Value!.Reason);

        var created = Assert.IsType<Created<PostSavedResponse>>(await ForumEndpoints.CreatePost(
            new PostRequest(board, topic, "Ignored reply title", "Reply"), http, identity, queries, commands, settings));
        var reply = (await queries.Post(created.Value!.Id, default))
            .Match(() => throw new InvalidOperationException(), value => value).Entity;
        Assert.Equal("", reply.Post.Title);
        Assert.Equal("Reply", reply.Post.Body);
        Assert.False(reply.Post.IsAnonymous);
    }

    [Fact]
    public async Task CreatePost_AnonymousCannotSubmit()
    {
        await using var context = _bed.Write();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await ForumEndpoints.CreatePost(
            new PostRequest(Guid.NewGuid(), null, "Title", "Body"),
            new DefaultHttpContext(), identity, new ForumQueries(context),
            new ForumPostCommands(context, Substitute.For<Behind.Common.Database.Modules.IModuleNotifications>()), Substitute.For<IOptionsMonitor<ForumSettings>>()));
    }

    [Fact]
    public async Task UserRules_AreVersionedAndDisabledOverridesHaveNoEffect()
    {
        await using var context = _bed.Write();
        var commands = new ForumUserModerationCommands(context, Users(_author));
        Assert.True(await commands.Ensure(_author, new ForumUserModeration(ModerationMode.Pre)));
        var queries = new ForumQueries(context);
        Assert.Equal(ModerationMode.Pre, (await queries.UserMode(_author, default))
            .Match(() => throw new InvalidOperationException("Expected a user moderation override."), value => value));
        Assert.Equal(PublicationState.Published, new ForumSettings().InitialState(None, await queries.UserMode(_author, default)));
        Assert.True(await commands.Delete(_author));
        Assert.True((await queries.UserMode(_author, default)).IsNone());
        Assert.True(await commands.Restore(_author));
        Assert.Equal(ModerationMode.Pre, (await queries.UserMode(_author, default))
            .Match(() => throw new InvalidOperationException("Expected a restored user moderation override."), value => value));
    }

    [Fact]
    public async Task DeletedListing_RequiresDeveloperPermission()
    {
        await using var context = _bed.Read();
        var result = await ForumEndpoints.ManagePosts(new DefaultHttpContext(), new ForumQueries(context),
            Users(_author), new FakeAuthorizationService(), null, null, true);

        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task OverrideEditors_RejectOverridesUntilTheirFeaturesAreEnabled()
    {
        await using var context = _bed.Write();
        var settings = Substitute.For<IOptionsMonitor<ForumSettings>>();
        settings.CurrentValue.Returns(new ForumSettings());
        var board = await ForumEndpoints.SaveBoard(
            new BoardRequest("Board", "", ModerationMode.Pre),
            new DefaultHttpContext(), new ForumBoardCommands(context), settings);
        var user = await ForumEndpoints.SaveRule(
            new UserRuleRequest(_author, ModerationMode.Pre),
            new DefaultHttpContext(), new ForumUserModerationCommands(context, Users(_author)), settings);

        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(board).StatusCode);
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(user).StatusCode);
        Assert.Empty(await context.ForumBoards.ToListAsync());
        Assert.Empty(await context.ForumUserModerations.ToListAsync());
    }

    [Fact]
    public async Task PublicAuthorProfiles_IncludePicturesWithoutSeparateEmailFields()
    {
        var board = await Board();
        var topic = await Post(board);
        await using var context = _bed.Read();
        var users = Substitute.For<IModuleUsers>();
        var picture = Guid.NewGuid();
        users.Find(default!, default).ReturnsForAnyArgs(new[] { new IModuleUsers.Profile(_author, "Ada", picture) });
        var result = await ForumEndpoints.GetPost(topic, new DefaultHttpContext(), new ForumQueries(context), users);
        var response = Assert.IsType<Ok<PostResponse>>(result).Value!;

        Assert.Equal("Ada", response.Author);
        Assert.Equal($"/profile/images/{picture}", response.PictureUrl);
        Assert.DoesNotContain("email", System.Text.Json.JsonSerializer.Serialize(response), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Ada Lovelace", "Ada Lovelace")]
    [InlineData("  Ada Lovelace  ", "Ada Lovelace")]
    [InlineData("", "user")]
    [InlineData("   ", "user")]
    public async Task TopicAndReplyLists_ResolveStoredNamesWithStablePublicTag(string name, string expected)
    {
        var board = await Board();
        await using (var context = _bed.Write())
        {
            var user = new HumanUser(name, [new Email("primary@example.com"), new Email("secondary@example.com")], None);
            await context.Users.AddAsync(user);
            context.Entry(user).Property<Guid>("Id").CurrentValue = _author;
            context.Entry(user.Emails.First()).Property<Guid>("Id").CurrentValue =
                Guid.Parse("00000000-0000-0000-0000-000000000001");
            context.Entry(user.Emails.Last()).Property<Guid>("Id").CurrentValue =
                Guid.Parse("00000000-0000-0000-0000-000000000002");
            await context.SaveChangesAsync();
        }

        var topic = await Post(board);
        await Post(board, topic);
        await using var read = _bed.Read();
        var profiles = new UserProfiles(read, _bed.Files);
        foreach (var topicId in new Guid?[] { null, topic })
        {
            var result = await ForumEndpoints.Posts(new DefaultHttpContext(), new ForumQueries(read),
                profiles, board, topicId, 1);
            var response = Assert.IsType<Ok<PostPage>>(result).Value!;
            var post = Assert.Single(response.Items);
            Assert.Equal(_author.ToUserLabel(expected), post.Author);
            Assert.Equal(_author, post.AuthorId);
            Assert.DoesNotContain("example.com", System.Text.Json.JsonSerializer.Serialize(post));
        }

        var details = Assert.IsType<Ok<PostResponse>>(
            await ForumEndpoints.GetPost(topic, new DefaultHttpContext(), new ForumQueries(read), profiles)).Value!;
        Assert.Equal(_author.ToUserLabel(expected), details.Author);
    }
}
