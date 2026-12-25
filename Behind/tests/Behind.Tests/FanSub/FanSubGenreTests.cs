using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.FanSub.Common;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.ContentLinks;
using Behind.FanSub.WebApi.Endpoints;
using Behind.FanSub.WebApi.Profile;
using Behind.Tests.Helpers;
using Behind.Sites.BehindDotHu.Database.Sqlite;
using Behind.Sites.BehindDotHu.Tools;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubGenreTests : IDisposable
{
    private readonly TestBed _bed = new();

    public void Dispose() => _bed.Dispose();

    [Fact]
    public async Task GenreCommandsTrimNamesAndRejectInvalidOrDuplicateNames()
    {
        var id = await _bed.CreateAsync(new GenreDraft(" Adventure "));

        var invalid = await _bed.SaveAsync(new GenreDraft(" "));
        var duplicate = await _bed.SaveAsync(new GenreDraft("adventure"));
        var page = await _bed.ListGenresAsync(search: "vent");

        Assert.Equal(FanSubRejections.InvalidGenreName, Rejection(invalid));
        Assert.Equal(FanSubRejections.DuplicateGenre, Rejection(duplicate));
        Assert.Equal(new GenreListing(id, 1, "Adventure", false), Assert.Single(page.Results.GetOrElse([])));
    }

    [Fact]
    public async Task CatalogDraftsRejectInvalidValuesAndMissingImages()
    {
        var (propertyId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Chapter", 1, workId));
        foreach (var draft in new[]
                 {
                     new IntellectualPropertyDraft(" ", ""),
                     new IntellectualPropertyDraft(new string('x', IntellectualProperty.MaxNameLength + 1), "")
                 })
        {
            Assert.Equal(FanSubRejections.InvalidName, Rejection(await _bed.SaveAsync(draft)));
        }
        Assert.Equal(FanSubRejections.InvalidDescription, Rejection(await _bed.SaveAsync(
            new IntellectualPropertyDraft("Property", new string('x', IntellectualProperty.MaxDescriptionLength + 1)))));
        Assert.Equal(FanSubRejections.UnknownIntellectualPropertyHeaderImage, Rejection(await _bed.SaveAsync(
            new IntellectualPropertyDraft("Property", "", Some(Guid.NewGuid())))));
        Assert.Equal(FanSubRejections.UnknownCatalogCoverImage, Rejection(await _bed.SaveAsync(
            new IntellectualPropertyDraft("Property", "", None, Some(Guid.NewGuid())))));

        var work = new WorkDraft("Work", "", WorkKind.Manga, propertyId);
        Assert.Equal(FanSubRejections.InvalidName, Rejection(await _bed.SaveAsync(work with { Name = " " })));
        Assert.Equal(FanSubRejections.InvalidName, Rejection(await _bed.SaveAsync(
            work with { Name = new string('x', Work.MaxNameLength + 1) })));
        Assert.Equal(FanSubRejections.InvalidDescription, Rejection(await _bed.SaveAsync(
            work with { Description = new string('x', Work.MaxDescriptionLength + 1) })));
        Assert.Equal(FanSubRejections.InvalidDescription, Rejection(await _bed.SaveAsync(
            work with { Description = null! })));
        Assert.Equal(FanSubRejections.InvalidWorkKind, Rejection(await _bed.SaveAsync(
            work with { Kind = (WorkKind)999 })));
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(await _bed.SaveAsync(
            work with { IntellectualPropertyId = Guid.NewGuid() })));
        Assert.Equal(FanSubRejections.UnknownCatalogCoverImage, Rejection(await _bed.SaveAsync(
            work with { CoverImageId = Some(Guid.NewGuid()) })));

        foreach (var group in new[]
                 {
                     new WorkGroupDraft("", 1, workId),
                     new WorkGroupDraft(new string('x', WorkGroup.MaxNameLength + 1), 1, workId),
                     new WorkGroupDraft("Group", -1, workId),
                     new WorkGroupDraft("Group", 1, workId, -1)
                 })
        {
            Assert.Equal(FanSubRejections.InvalidWorkGroup, Rejection(await _bed.SaveAsync(group)));
        }
        foreach (var unit in new[]
                 {
                     new WorkUnitDraft("", 2, workId),
                     new WorkUnitDraft(new string('x', WorkUnit.MaxNameLength + 1), 2, workId),
                     new WorkUnitDraft("Chapter", -1, workId)
                 })
        {
            Assert.Equal(FanSubRejections.InvalidWorkUnit, Rejection(await _bed.SaveAsync(unit)));
        }
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(await _bed.SaveAsync(
            new WorkUnitDraft("Chapter", 2, Guid.NewGuid()))));
        Assert.Equal(FanSubRejections.InvalidLocale, Rejection(await _bed.SaveAsync(new ReleaseDraft(unitId, " ", ""))));
        Assert.Equal(FanSubRejections.InvalidLocale, Rejection(await _bed.SaveAsync(
            new ReleaseDraft(unitId, new string('x', Release.MaxLocaleLength + 1), ""))));
        Assert.Equal(FanSubRejections.InvalidReleaseDescription, Rejection(await _bed.SaveAsync(
            new ReleaseDraft(unitId, "en", new string('x', Release.MaxDescriptionLength + 1)))));
        Assert.Equal(FanSubRejections.InvalidReleaseDescription, Rejection(await _bed.SaveAsync(
            new ReleaseDraft(unitId, "en", null!))));
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(await _bed.SaveAsync(
            new ReleaseDraft(Guid.NewGuid(), "en", ""))));
    }

    [Fact]
    public async Task WorkProgressRejectsInvalidCountsLocalesAndDuplicates()
    {
        var (propertyId, _) = await _bed.CreateOwnerChainAsync();
        var work = new WorkDraft("Work", "", WorkKind.Manga, propertyId);
        var valid = new WorkTranslationProgress("en", Some(1), Some(2), None, None);
        var invalid = new[]
        {
            valid with { Locale = "" },
            valid with { Locale = " en " },
            valid with { Locale = new string('x', Release.MaxLocaleLength + 1) },
            valid with { CompletedUnits = Some(-1) },
            valid with { TotalUnits = Some(-1) },
            valid with { CompletedUnits = Some(3) },
            valid with { CompletedUnits = None, TotalUnits = None, CompletedGroups = Some(-1) },
            valid with { CompletedUnits = None, TotalUnits = None, TotalGroups = Some(-1) },
            valid with { CompletedUnits = None, TotalUnits = None, CompletedGroups = Some(3), TotalGroups = Some(2) },
            valid with { CompletedUnits = None, TotalUnits = None }
        };
        foreach (var progress in invalid)
        {
            Assert.Equal(FanSubRejections.InvalidWorkProgress, Rejection(await _bed.SaveAsync(
                work with { TranslationProgress = [progress] })));
        }
        Assert.Equal(FanSubRejections.InvalidWorkProgress, Rejection(await _bed.SaveAsync(
            work with { TranslationProgress = [valid, valid with { Locale = "EN" }] })));
        Assert.Equal(FanSubRejections.InvalidWorkProgress, Rejection(await _bed.SaveAsync(
            work with { Status = (WorkStatus)999 })));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            work with { TranslationProgress = [valid] }));
    }

    [Fact]
    public async Task GenreManagementLifecycleSnapshotsRejectStaleTokensAndProtectAssignments()
    {
        var (ipId, _) = await _bed.CreateOwnerChainAsync();
        var genreId = await _bed.CreateAsync(new GenreDraft("Adventure"));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new IntellectualPropertyGenreDraft(ipId, genreId)));

        var active = Assert.Single((await _bed.ListGenresAsync(
            state: DeletionState.Active, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(0, active.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied, await _bed.WithCommandsAsync<GenreDraft, VersionedLifecycleResult>(
            commands => commands.DeleteObserved(genreId, active.Version, active.LifecycleToken)));

        var deleted = Assert.Single((await _bed.ListGenresAsync(
            state: DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(1, deleted.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict, await _bed.WithCommandsAsync<GenreDraft, VersionedLifecycleResult>(
            commands => commands.RestoreObserved(genreId, deleted.Version, active.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Applied, await _bed.WithCommandsAsync<GenreDraft, VersionedLifecycleResult>(
            commands => commands.RestoreObserved(genreId, deleted.Version, deleted.LifecycleToken)));

        var restored = Assert.Single((await _bed.ListGenresAsync(
            state: DeletionState.Active, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restored.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict, await _bed.WithCommandsAsync<GenreDraft, VersionedLifecycleResult>(
            commands => commands.DeleteObserved(genreId, restored.Version, deleted.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Applied, await _bed.WithCommandsAsync<GenreDraft, VersionedLifecycleResult>(
            commands => commands.DeleteObserved(genreId, restored.Version, restored.LifecycleToken)));

        var deletedAgain = Assert.Single((await _bed.ListGenresAsync(
            state: DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(3, deletedAgain.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await _bed.WithCommandsAsync<GenreDraft, VersionedLifecycleResult>(
                commands => commands.HardDeleteObserved(
                    genreId, deletedAgain.Version, deletedAgain.LifecycleToken)));
    }

    [Fact]
    public async Task CatalogAliasesAreUniqueVersionedAndRequireVisibleOwners()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        foreach (var invalid in new[]
                 {
                     new CatalogAliasDraft(ipId, CatalogAliasOwnerScope.IntellectualProperty, " "),
                     new CatalogAliasDraft(ipId, CatalogAliasOwnerScope.IntellectualProperty,
                         new string('x', CatalogAlias.MaxNameLength + 1)),
                     new CatalogAliasDraft(ipId, (CatalogAliasOwnerScope)99, "Title")
                 })
        {
            Assert.Equal(FanSubRejections.InvalidCatalogAlias, Rejection(await _bed.SaveAsync(invalid)));
        }
        var ipAlias = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new CatalogAliasDraft(
                ipId,
                CatalogAliasOwnerScope.IntellectualProperty,
                "  Original Title  ")));
        var workAlias = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new CatalogAliasDraft(
                workId,
                CatalogAliasOwnerScope.Work,
                "Working Title")));
        var duplicate = await _bed.SaveAsync(new CatalogAliasDraft(
            ipId,
            CatalogAliasOwnerScope.IntellectualProperty,
            "original title"));
        var unknownOwner = await _bed.SaveAsync(new CatalogAliasDraft(
            Guid.NewGuid(),
            CatalogAliasOwnerScope.Work,
            "Unknown Work"));
        var changed = await _bed.WithCommandsAsync<CatalogAliasDraft, VersionedSaveResult>(
            commands => commands.Update(
                ipAlias.Id.Key,
                ipAlias.Id.Version,
                new CatalogAliasDraft(ipId, CatalogAliasOwnerScope.IntellectualProperty, "Updated Title")));
        var list = await _bed.ListCatalogAliasesAsync(
            CatalogAliasOwnerScope.IntellectualProperty,
            ipId);
        var visible = await _bed.ListCatalogAliasesAsync(
            CatalogAliasOwnerScope.Work,
            workId,
            hiddenOwnerId: Some(ipId));
        var labels = await _bed.GetAuditLabelsAsync(ipAlias.Id.Key);

        Assert.Equal(FanSubRejections.DuplicateCatalogAlias, Rejection(duplicate));
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(unknownOwner));
        var updated = Assert.IsType<VersionedSaveResult.Saved>(changed);
        Assert.Equal(ipAlias.Id.Key, updated.Id.Key);
        Assert.Equal(2, updated.Id.Version);
        Assert.Equal("Updated Title", Assert.Single(list.Results.GetOrElse([])).Name);
        Assert.Equal(1, list.Total);
        Assert.Empty(visible.Results.GetOrElse([]));
        Assert.Contains(new AuditLabel(ipAlias.Id.Key, "Updated Title (IntellectualProperty alias)"), labels);

        var moved = await _bed.WithCommandsAsync<CatalogAliasDraft, VersionedSaveResult>(
            commands => commands.Update(
                ipAlias.Id.Key,
                updated.Id.Version,
                new CatalogAliasDraft(workId, CatalogAliasOwnerScope.Work, "Moved Alias")));
        Assert.Equal(
            FanSubRejections.CatalogAliasOwnerChanged,
            Rejection(moved));
        Assert.Equal(workId, Assert.Single(
            (await _bed.ListCatalogAliasesAsync(CatalogAliasOwnerScope.Work, workId))
            .Results.GetOrElse([])).OwnerId);
        Assert.Equal(workAlias.Id.Key, Assert.Single(
            (await _bed.ListCatalogAliasesAsync(CatalogAliasOwnerScope.Work, workId))
            .Results.GetOrElse([])).Id);
        await using (var context = _bed.Read())
        {
            var queries = new FanSubCatalogQueries(context);
            Assert.True((await queries.FindCatalogAlias(Guid.NewGuid())).IsNone());
            Assert.Equal("Updated Title", (await queries.FindCatalogAlias(ipAlias.Id.Key))
                .Match(() => throw new InvalidOperationException("Alias not found."), alias => alias.Name));
            Assert.Equal("Working Title", (await queries.FindCatalogAlias(workAlias.Id.Key))
                .Match(() => throw new InvalidOperationException("Alias not found."), alias => alias.Name));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => queries.ListCatalogAliases(
                (CatalogAliasOwnerScope)99, ipId, new ListRequest(new Flipper(1, 10), None, None)));
        }
        Assert.True(await _bed.WithCommandsAsync<IntellectualPropertyDraft, bool>(commands => commands.Delete(ipId)));
        await using (var context = _bed.Read())
        {
            var queries = new FanSubCatalogQueries(context);
            Assert.True((await queries.FindCatalogAlias(ipAlias.Id.Key)).IsNone());
            Assert.True((await queries.FindCatalogAlias(workAlias.Id.Key)).IsNone());
            Assert.Empty((await queries.ListCatalogAliases(CatalogAliasOwnerScope.Work, workId,
                new ListRequest(new Flipper(1, 10), None, None), includeLifecycleTokens: true))
                .Results.GetOrElse([]));
        }
    }

    [Fact]
    public async Task CatalogAliasLifecycleSnapshotsRejectStaleTokens()
    {
        var (ipId, _) = await _bed.CreateOwnerChainAsync();
        var saved = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new CatalogAliasDraft(
               ipId,
               CatalogAliasOwnerScope.IntellectualProperty,
               "Original Title")));

        var active = Assert.Single((await _bed.ListCatalogAliasesAsync(
            CatalogAliasOwnerScope.IntellectualProperty,
            ipId,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(0, active.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<CatalogAliasDraft, VersionedLifecycleResult>(
               commands => commands.DeleteObserved(saved.Id.Key, active.Version, active.LifecycleToken)));

        var deleted = Assert.Single((await _bed.ListCatalogAliasesAsync(
            CatalogAliasOwnerScope.IntellectualProperty,
            ipId,
            state: DeletionState.Deleted,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(1, deleted.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await _bed.WithCommandsAsync<CatalogAliasDraft, VersionedLifecycleResult>(
               commands => commands.RestoreObserved(saved.Id.Key, deleted.Version, active.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<CatalogAliasDraft, VersionedLifecycleResult>(
               commands => commands.RestoreObserved(saved.Id.Key, deleted.Version, deleted.LifecycleToken)));

        var restored = Assert.Single((await _bed.ListCatalogAliasesAsync(
            CatalogAliasOwnerScope.IntellectualProperty,
            ipId,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restored.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await _bed.WithCommandsAsync<CatalogAliasDraft, VersionedLifecycleResult>(
               commands => commands.DeleteObserved(saved.Id.Key, restored.Version, deleted.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<CatalogAliasDraft, VersionedLifecycleResult>(
               commands => commands.DeleteObserved(saved.Id.Key, restored.Version, restored.LifecycleToken)));

        var deletedAgain = Assert.Single((await _bed.ListCatalogAliasesAsync(
            CatalogAliasOwnerScope.IntellectualProperty,
            ipId,
            state: DeletionState.Deleted,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(3, deletedAgain.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<CatalogAliasDraft, VersionedLifecycleResult>(
               commands => commands.HardDeleteObserved(
                   saved.Id.Key, deletedAgain.Version, deletedAgain.LifecycleToken)));
    }

    [Fact]
    public async Task WorkRelationshipLifecycleSnapshotsRejectStaleTokensAcrossDeleteRestoreCycles()
    {
        var (ipId, sourceWorkId) = await _bed.CreateOwnerChainAsync();
        var targetWorkId = await _bed.CreateAsync(new WorkDraft(
            "Related work", string.Empty, WorkKind.Manga, ipId));
        Assert.Equal(FanSubRejections.InvalidRelationshipKind, Rejection(await _bed.SaveAsync(
            new WorkRelationshipDraft(sourceWorkId, targetWorkId, (WorkRelationshipKind)999))));
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(await _bed.SaveAsync(
            new WorkRelationshipDraft(sourceWorkId, Guid.NewGuid(), WorkRelationshipKind.Sequel))));
        Assert.Equal(HardDeleteResult.NotFound,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, HardDeleteResult>(
                commands => commands.HardDelete(Guid.NewGuid())));
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new WorkRelationshipDraft(sourceWorkId, targetWorkId, WorkRelationshipKind.Sequel)));

        var active = Assert.Single((await _bed.ListWorkRelationshipsAsync(
            sourceWorkId, includeLifecycleTokens: true)).Results.GetOrElse([]));
        await using (var context = _bed.Read())
        {
            var queries = new FanSubCatalogQueries(context);
            Assert.True((await queries.FindWorkRelationship(Guid.NewGuid())).IsNone());
            Assert.Equal(targetWorkId, (await queries.FindWorkRelationship(saved.Id.Key))
                .Match(() => throw new InvalidOperationException("Relationship not found."), relationship => relationship.TargetWorkId));
        }
        Assert.Equal(0, active.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(saved.Id.Key, active.Version, active.LifecycleToken)));

        var deleted = Assert.Single((await _bed.ListWorkRelationshipsAsync(
            sourceWorkId, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.True(deleted.IsDeleted);
        Assert.Equal(1, deleted.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.RestoreObserved(saved.Id.Key, deleted.Version, active.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.RestoreObserved(saved.Id.Key, deleted.Version, deleted.LifecycleToken)));

        var restored = Assert.Single((await _bed.ListWorkRelationshipsAsync(
            sourceWorkId, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restored.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(saved.Id.Key, restored.Version, deleted.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(saved.Id.Key, restored.Version, restored.LifecycleToken)));

        var deletedAgain = Assert.Single((await _bed.ListWorkRelationshipsAsync(
            sourceWorkId, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(3, deletedAgain.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.HardDeleteObserved(
                    saved.Id.Key, deletedAgain.Version, active.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.HardDeleteObserved(
                    saved.Id.Key, deletedAgain.Version, deletedAgain.LifecycleToken)));
    }

    [Fact]
    public async Task WorkRelationshipLifecycleRejectsMutationsWhenEitherOwnerIsHidden()
    {
        var (ipId, sourceWorkId) = await _bed.CreateOwnerChainAsync();
        var targetWorkId = await _bed.CreateAsync(new WorkDraft(
            "Related work", string.Empty, WorkKind.Manga, ipId));
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new WorkRelationshipDraft(sourceWorkId, targetWorkId, WorkRelationshipKind.Sequel)));
        var active = Assert.Single((await _bed.ListWorkRelationshipsAsync(
            sourceWorkId, includeLifecycleTokens: true)).Results.GetOrElse([]));

        Assert.True(await _bed.WithCommandsAsync<WorkDraft, bool>(commands => commands.Delete(targetWorkId)));
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(saved.Id.Key, active.Version, active.LifecycleToken)));
        Assert.Empty((await _bed.ListWorkRelationshipsAsync(
            sourceWorkId, hiddenWorkId: Some(targetWorkId))).Results.GetOrElse([]));

        Assert.True(await _bed.WithCommandsAsync<WorkDraft, bool>(commands => commands.Restore(targetWorkId)));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(saved.Id.Key, active.Version, active.LifecycleToken)));
        var deleted = Assert.Single((await _bed.ListWorkRelationshipsAsync(
            sourceWorkId, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));

        Assert.True(await _bed.WithCommandsAsync<WorkDraft, bool>(commands => commands.Delete(targetWorkId)));
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.RestoreObserved(saved.Id.Key, deleted.Version, deleted.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await _bed.WithCommandsAsync<WorkRelationshipDraft, VersionedLifecycleResult>(
                commands => commands.HardDeleteObserved(saved.Id.Key, deleted.Version, deleted.LifecycleToken)));
    }

    [Fact]
    public async Task WorkRelationshipHardDeleteRespectsAnExistingTransaction()
    {
        var (propertyId, sourceId) = await _bed.CreateOwnerChainAsync();
        var targetId = await _bed.CreateAsync(new WorkDraft("Target", "", WorkKind.Manga, propertyId));
        var relationship = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new WorkRelationshipDraft(sourceId, targetId, WorkRelationshipKind.Sequel)));
        Assert.True(await _bed.WithCommandsAsync<WorkRelationshipDraft, bool>(
            commands => commands.Delete(relationship.Id.Key)));

        await using (var context = _bed.Write())
        {
            await using var transaction = await context.Database.BeginTransactionAsync();
            Assert.Equal(VersionedLifecycleResult.Applied,
                await new WorkRelationshipCommands(context).HardDeleteObserved(relationship.Id.Key, 1, 1));
            await transaction.RollbackAsync();
        }

        var deleted = await _bed.ListWorkRelationshipsAsync(sourceId, DeletionState.Deleted);
        Assert.Equal(relationship.Id.Key, Assert.Single(deleted.Results.GetOrElse([])).Id);
    }

    [Fact]
    public async Task TeamCommandsNormalizeProfilesAndAllowSharedShortCodes()
    {
        var id = await _bed.CreateAsync(new FanSubTeamDraft(
            "  Example Fansub  ",
            " EXAMPLE ",
            ImmutableArray.Create(" Alice ", "Bob"),
            Some(" https://example.org/team "),
            "  A short description.  ",
            None));

        var duplicateDraft = new FanSubTeamDraft(
            "Another Team",
            "example",
            ImmutableArray.Create("Charlie"),
            None,
            "A description.",
            None);
        var duplicate = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(duplicateDraft));
        var duplicateUpdate = await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(
                duplicate.Id.Key,
                duplicate.Id.Version,
                duplicateDraft with { ShortCode = "EXAMPLE" }));
        var invalid = await _bed.SaveAsync(new FanSubTeamDraft(
            "Invalid Team",
            "INVALID",
            ImmutableArray.Create("Alice", " alice "),
            Some("javascript:alert(1)"),
            "A description.",
            None));
        var unknownLogo = await _bed.SaveAsync(new FanSubTeamDraft(
            "Unknown Logo Team",
            "UNKNOWN",
            ImmutableArray.Create("Dana"),
            None,
            "A description.",
            Some(Guid.NewGuid())));

        var logoId = await _bed.Files.Add(new IModuleFiles.Upload(
            FanSubFileTypes.TeamLogos,
            "team-logo.png",
            "image/png",
            [1, 2, 3]));
        var logoUpdate = await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(
                id,
                1,
                new FanSubTeamDraft(
                    "Example Fansub",
                    "EXAMPLE",
                    ImmutableArray.Create("Alice", "Bob"),
                    Some("https://example.org/team"),
                    "A short description.",
                    Some(logoId))));
        var scopedLogo = await _bed.Files.GetScoped(FanSubFileTypes.TeamLogos, id, logoId);
        var found = await _bed.FindTeamAsync(id);
        var page = await _bed.ListTeamsAsync(search: "example");

        Assert.NotEqual(id, duplicate.Id.Key);
        Assert.IsType<VersionedSaveResult.Saved>(duplicateUpdate);
        Assert.Equal(FanSubRejections.InvalidTeamProfile, Rejection(invalid));
        Assert.Equal(FanSubRejections.UnknownTeamLogo, Rejection(unknownLogo));
        Assert.IsType<VersionedSaveResult.Saved>(logoUpdate);
        Assert.False(scopedLogo.IsNone());
        var listing = found.Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal("Example Fansub", listing.FullName);
        Assert.Equal("EXAMPLE", listing.ShortCode);
        Assert.Equal(new[] { "Alice", "Bob" }, listing.Members);
        Assert.Equal(Some("https://example.org/team"), listing.WebsiteUrl);
        Assert.Equal("A short description.", listing.Description);
        Assert.Equal(Some(logoId), listing.LogoId);
        Assert.Equal(2, page.Total);
        Assert.Equal(new[] { id, duplicate.Id.Key }.Order(), page.Results.GetOrElse([]).Select(team => team.Id).Order());
    }

    [Fact]
    public async Task TeamRegistrationAllowsSharedShortCodes()
    {
        var draft = new FanSubTeamDraft("First team", "SHARED", [], None, "A team.", None);
        var submitterId = Guid.NewGuid();
        var first = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(
            await _bed.WithRegistrationCommandsAsync(commands => commands.Submit(draft, submitterId)));
        var second = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(
            await _bed.WithRegistrationCommandsAsync(commands =>
                commands.Submit(draft with { FullName = "Second team", ShortCode = "shared" }, submitterId)));

        Assert.NotEqual(first.Team.Key, second.Team.Key);
        Assert.NotEqual(first.Request.Key, second.Request.Key);
        Assert.Equal(Some(first.Team.Key), (await _bed.FindTeamRegistrationAsync(first.Request.Key)).Map(item => item.TeamId));
        Assert.Equal(Some(second.Team.Key), (await _bed.FindTeamRegistrationAsync(second.Request.Key)).Map(item => item.TeamId));
    }

    [Fact]
    public async Task TeamCanBeCreatedWithoutRosterNames()
    {
        var saved = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(new FanSubTeamDraft(
            "New Team", "NEW_TEAM", ImmutableArray<string>.Empty, None, "A new team.", None)));
        var team = await _bed.FindTeamAsync(saved.Id.Key);
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unit = await _bed.CreateAsync(new WorkUnitDraft("Part", 1, workId));
        var release = await _bed.CreateAsync(new ReleaseDraft(unit, "en-US", "Draft"));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(release, 1, saved.Id.Key, saved.Id.Version)));
        var upload = await _bed.UploadPageAsync(release, 1, saved.Id.Key, Guid.NewGuid(), "page.png", TestImages.Png(16, 16));

        Assert.Empty(team.Match(() => throw new InvalidOperationException(), value => value.Members));
        Assert.IsType<VersionedSaveResult.NotFound>(Assert.IsType<ReleasePageUploadResult.Failed>(upload).Result);
    }

    [Fact]
    public async Task TeamRegistrationNotificationsRespectReviewAndSourceVisibility()
    {
        var submitter = Guid.NewGuid();
        var moderator = Guid.NewGuid();
        var submitted = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(
            await _bed.WithRegistrationCommandsAsync(commands => commands.Submit(
                new FanSubTeamDraft("Test team", "TEST", ["Member"], None, "A team", None), submitter)));

        await using var context = _bed.Read();
        var store = new NotificationStore(context);
        var access = new FanSubNotificationAccess(context);
        var pending = Assert.Single(await store.Candidates(moderator));
        Assert.Equal("fansub.notifications.registrationPending", pending.TitleKey);
        var pendingNotice = new ModuleNotification(pending.ModuleKey, pending.EventKey, pending.TitleKey,
            pending.Link, None, Some(FanSubModuleNames.TeamRegistrationModerationGrant));
        Assert.True(await access.CanReadForUser(moderator, pendingNotice, default));
        Assert.False(await access.CanReadForUser(moderator, pendingNotice with { EventKey = "invalid" }, default));
        Assert.False(await access.CanReadForUser(moderator, pendingNotice with { RequiredGrant = None }, default));
        Assert.False(await access.CanReadForUser(moderator, pendingNotice with { RecipientId = Some(moderator) }, default));

        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(submitted.Request.Key, submitted.Request.Version, moderator,
                FanSubTeamRegistrationStatus.Approved, None)));
        Assert.False(await access.CanReadForUser(moderator, pendingNotice, default));
        var approved = Assert.Single(await store.Candidates(submitter),
            item => item.TitleKey == "fansub.notifications.registrationApproved");
        var approvedNotice = new ModuleNotification(approved.ModuleKey, approved.EventKey, approved.TitleKey,
            approved.Link, Some(submitter), None);
        Assert.True(await access.CanReadForUser(submitter, approvedNotice, default));
        Assert.False(await access.CanReadForUser(Guid.NewGuid(), approvedNotice, default));
        Assert.False(await access.CanReadForUser(moderator,
            approvedNotice with { RecipientId = Some(moderator) }, default));

        Assert.True(await _bed.WithCommandsAsync<FanSubTeamDraft, bool>(
            commands => commands.Delete(submitted.Team.Key)));
        Assert.False(await access.CanReadForUser(submitter, approvedNotice, default));
    }

    [Fact]
    public async Task TeamRegistrationRequestsAreReviewedAgainstTheSubmittedProfileVersion()
    {
        var submitterId = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();
        var teamProfile = new FanSubTeamDraft(
            "Requester Fansub",
            "REQUESTER",
            ImmutableArray.Create("Eve"),
            None,
            "Submitted profile",
            None);
        var invalid = await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Submit(teamProfile with { WebsiteUrl = Some("javascript:alert(1)") }, submitterId));
        var submitted = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(
            await _bed.WithRegistrationCommandsAsync(commands =>
                commands.Submit(teamProfile, submitterId)));

        Assert.IsType<FanSubTeamRegistrationSubmissionResult.Rejected>(invalid);

        var changedProfile = await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(
                submitted.Team.Key,
                submitted.Team.Version,
                teamProfile with { FullName = "Updated Requester Fansub" }));
        Assert.IsType<VersionedSaveResult.Saved>(changedProfile);

        var pending = await _bed.FindTeamRegistrationAsync(submitted.Request.Key);
        var pendingList = await _bed.ListTeamRegistrationsAsync(FanSubTeamRegistrationStatus.Pending);
        var pendingRequest = pending.Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal(1, pendingList.Total);
        Assert.Equal(submitted.Team.Key, pendingRequest.TeamId);
        Assert.Equal(submitted.Team.Version, pendingRequest.TeamVersion);
        Assert.Equal(submitterId, pendingRequest.SubmittedBy);
        Assert.Equal(FanSubTeamRegistrationStatus.Pending, pendingRequest.Status);
        Assert.Equal("Requester Fansub", pendingRequest.TeamFullName);
        Assert.True(pendingRequest.ReviewedBy.IsNone());

        foreach (var (reviewer, decision, note) in new[]
                 {
                     (Guid.Empty, FanSubTeamRegistrationStatus.Approved, (Option<string>)None),
                     (reviewerId, (FanSubTeamRegistrationStatus)999, (Option<string>)None),
                     (reviewerId, FanSubTeamRegistrationStatus.Approved,
                         Some(new string('x', FanSubTeamRegistrationRequest.MaxDecisionNoteLength + 1)))
                 })
        {
            Assert.Equal(FanSubRejections.InvalidRegistrationDecision, Rejection(
                await _bed.WithRegistrationCommandsAsync(commands =>
                    commands.Review(submitted.Request.Key, submitted.Request.Version, reviewer, decision, note))));
        }
        Assert.Equal(FanSubRejections.InvalidRegistrationAccount, Rejection(
            await _bed.WithRegistrationCommandsAsync(commands =>
                commands.RequestCurrentProfileReview(submitted.Request.Key, submitted.Request.Version, Guid.Empty))));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.RequestCurrentProfileReview(Guid.NewGuid(), 1, submitterId)));

        var reviewed = await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(
                submitted.Request.Key,
                submitted.Request.Version,
                reviewerId,
                FanSubTeamRegistrationStatus.Approved,
                Some("Profile checked")));
        Assert.IsType<VersionedSaveResult.Saved>(reviewed);

        var approved = await _bed.FindTeamRegistrationAsync(submitted.Request.Key);
        var approvedList = await _bed.ListTeamRegistrationsAsync(FanSubTeamRegistrationStatus.Approved);
        var approvedRequest = approved.Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal(1, approvedList.Total);
        Assert.Equal(2, approvedRequest.Version);
        Assert.Equal(1, approvedRequest.TeamVersion);
        Assert.Equal(FanSubTeamRegistrationStatus.Approved, approvedRequest.Status);
        Assert.Equal(Some(reviewerId), approvedRequest.ReviewedBy);
        Assert.False(approvedRequest.ReviewedAt.IsNone());
        Assert.Equal(Some("Profile checked"), approvedRequest.DecisionNote);
        Assert.Contains(
            new AuditLabel(submitted.Request.Key, "REQUESTER registration request"),
            await _bed.GetAuditLabelsAsync(submitted.Request.Key));
        Assert.True(await _bed.WithCommandsAsync<FanSubTeamDraft, bool>(
            commands => commands.Delete(submitted.Team.Key)));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.RequestCurrentProfileReview(submitted.Request.Key, 2, submitterId)));
        Assert.Equal(
            HardDeleteResult.Rejected,
            await _bed.WithCommandsAsync<FanSubTeamDraft, HardDeleteResult>(
                commands => commands.HardDelete(submitted.Team.Key)));
        var retainedRegistration = await _bed.FindTeamRegistrationAsync(submitted.Request.Key);
        var retainedStatus = retainedRegistration.Map(value => value.Status);
        Assert.Equal(
            Some(FanSubTeamRegistrationStatus.Approved),
            retainedStatus);

        var repeatedReview = await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(
                submitted.Request.Key,
                approvedRequest.Version,
                reviewerId,
                FanSubTeamRegistrationStatus.Rejected,
                None));
        Assert.Equal(
            FanSubRejections.RegistrationAlreadyReviewed,
            Assert.IsType<VersionedSaveResult.Rejected>(repeatedReview).Reason);

        Assert.IsType<VersionedSaveResult.Rejected>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(
                submitted.Request.Key,
                approvedRequest.Version,
                reviewerId,
                (FanSubTeamRegistrationStatus)999,
                None)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(
                submitted.Request.Key,
                999,
                reviewerId,
                FanSubTeamRegistrationStatus.Approved,
                None)));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(
                Guid.NewGuid(),
                1,
                reviewerId,
                FanSubTeamRegistrationStatus.Approved,
                None)));

        var rejectedSubmission = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(
            await _bed.WithRegistrationCommandsAsync(commands =>
                commands.Submit(
                    teamProfile with
                    {
                        FullName = "Rejected Fansub",
                        ShortCode = "REJECTED"
                    },
                    submitterId)));
        var rejection = await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(
                rejectedSubmission.Request.Key,
                rejectedSubmission.Request.Version,
                reviewerId,
                FanSubTeamRegistrationStatus.Rejected,
                Some("Please revise the team profile")));
        Assert.IsType<VersionedSaveResult.Saved>(rejection);
        var rejectedList = await _bed.ListTeamRegistrationsAsync(FanSubTeamRegistrationStatus.Rejected);
        Assert.Equal(1, rejectedList.Total);
        Assert.Equal(
            Some("Please revise the team profile"),
            Assert.Single(rejectedList.Results.GetOrElse([])).DecisionNote);
        await using var notificationsContext = _bed.Read();
        var notices = await new NotificationStore(notificationsContext).Candidates(submitterId);
        Assert.Contains(notices, notice =>
            notice.TitleKey == "fansub.notifications.registrationRejected"
            && notice.RecipientId == submitterId);
    }

    [Fact]
    public async Task WorkGenreCommandsRequireVisibleReferencesAndRejectDuplicateAssignments()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var genreId = await _bed.CreateAsync(new GenreDraft("Adventure"));

        var unknownOwner = await _bed.SaveAsync(new WorkGenreDraft(Guid.NewGuid(), genreId));
        var created = await _bed.SaveAsync(new WorkGenreDraft(workId, genreId));
        var duplicate = await _bed.SaveAsync(new WorkGenreDraft(workId, genreId));
        var hiddenOwner = await _bed.SaveWorkGenreWithHiddenContentAsync(workId, genreId, ipId);
        var assignments = await _bed.ListWorkAssignmentsAsync(workId);

        Assert.Equal(FanSubRejections.UnknownReference, Rejection(unknownOwner));
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(hiddenOwner));
        Assert.IsType<VersionedSaveResult.Saved>(created);
        Assert.Equal(FanSubRejections.DuplicateAssignment, Rejection(duplicate));
        var assignment = Assert.Single(assignments.Results.GetOrElse([]));
        Assert.Equal(workId, assignment.OwnerId);
        Assert.Equal(genreId, assignment.GenreId);
    }

    [Fact]
    public async Task DeletedWorkGenreAssignmentsAppearOnlyInTheDeletedState()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var genreId = await _bed.CreateAsync(new GenreDraft("Adventure"));
        var saved = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new WorkGenreDraft(workId, genreId)));
        var deleted = await _bed.WithCommandsAsync<WorkGenreDraft, bool>(
            commands => commands.Delete(saved.Id.Key));

        var activeAssignments = await _bed.ListWorkAssignmentsAsync(workId);
        var deletedAssignments = await _bed.ListWorkAssignmentsAsync(workId, DeletionState.Deleted);

        Assert.True(deleted);
        Assert.Empty(activeAssignments.Results.GetOrElse([]));
        Assert.True(Assert.Single(deletedAssignments.Results.GetOrElse([])).IsDeleted);
    }

    [Fact]
    public async Task AssignmentLifecycleRequiresVisibleOwnerAndRejectsDuplicateRestore()
    {
        var (propertyId, workId) = await _bed.CreateOwnerChainAsync();
        var genreId = await _bed.CreateAsync(new GenreDraft("Lifecycle genre"));
        await using var context = _bed.Write();
        await ExerciseAssignmentLifecycle(context, propertyId, workId, genreId);
    }

    internal static async Task ExerciseAssignmentLifecycle(
        IFanSubContext context, Guid propertyId, Guid workId, Guid genreId)
    {
        var queries = new FanSubGenreQueries(context);
        var request = new ListRequest(new Flipper(1, 10), None, None);
        var propertyCommands = new IntellectualPropertyGenreCommands(context);
        var workCommands = new WorkGenreCommands(context);
        var property = Assert.IsType<VersionedSaveResult.Saved>(
            await propertyCommands.Create(new IntellectualPropertyGenreDraft(propertyId, genreId)));
        var work = Assert.IsType<VersionedSaveResult.Saved>(
            await workCommands.Create(new WorkGenreDraft(workId, genreId)));
        var propertyRow = Assert.Single((await queries.ListIntellectualPropertyAssignments(
            propertyId, request, includeLifecycleTokens: true)).Results.GetOrElse([]));
        var workRow = Assert.Single((await queries.ListWorkAssignments(
            workId, request, includeLifecycleTokens: true)).Results.GetOrElse([]));

        Assert.Equal(VersionedLifecycleResult.Conflict,
            await propertyCommands.DeleteObserved(property.Id.Key, propertyRow.Version + 1, propertyRow.LifecycleToken));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await propertyCommands.DeleteObserved(property.Id.Key, propertyRow.Version, propertyRow.LifecycleToken));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await workCommands.DeleteObserved(work.Id.Key, workRow.Version, workRow.LifecycleToken));

        var deletedProperty = Assert.Single((await queries.ListIntellectualPropertyAssignments(
            propertyId, request, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        var deletedWork = Assert.Single((await queries.ListWorkAssignments(
            workId, request, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await workCommands.RestoreObserved(work.Id.Key, deletedWork.Version, workRow.LifecycleToken));

        if (context is IContentRestrictionContext restrictions)
        {
            restrictions.HiddenContentIds = [propertyId];
            Assert.Equal(VersionedLifecycleResult.Rejected,
                await propertyCommands.RestoreObserved(property.Id.Key, deletedProperty.Version, deletedProperty.LifecycleToken));
            Assert.Equal(VersionedLifecycleResult.Rejected,
                await workCommands.HardDeleteObserved(work.Id.Key, deletedWork.Version, deletedWork.LifecycleToken));
            restrictions.HiddenContentIds = [];
        }

        var duplicateProperty = Assert.IsType<VersionedSaveResult.Saved>(
            await propertyCommands.Create(new IntellectualPropertyGenreDraft(propertyId, genreId)));
        var duplicateWork = Assert.IsType<VersionedSaveResult.Saved>(
            await workCommands.Create(new WorkGenreDraft(workId, genreId)));
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await propertyCommands.RestoreObserved(property.Id.Key, deletedProperty.Version, deletedProperty.LifecycleToken));
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await workCommands.RestoreObserved(work.Id.Key, deletedWork.Version, deletedWork.LifecycleToken));
        Assert.True(await propertyCommands.Delete(duplicateProperty.Id.Key));
        Assert.True(await workCommands.Delete(duplicateWork.Id.Key));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await propertyCommands.RestoreObserved(property.Id.Key, deletedProperty.Version, deletedProperty.LifecycleToken));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await workCommands.RestoreObserved(work.Id.Key, deletedWork.Version, deletedWork.LifecycleToken));
        var restoredWork = Assert.Single((await queries.ListWorkAssignments(
            workId, request, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await workCommands.DeleteObserved(work.Id.Key, restoredWork.Version, restoredWork.LifecycleToken));
        deletedWork = Assert.Single((await queries.ListWorkAssignments(
            workId, request, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([])
            .Where(item => item.Id == work.Id.Key));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await workCommands.HardDeleteObserved(work.Id.Key, deletedWork.Version, deletedWork.LifecycleToken));
    }

    [Fact]
    public async Task EffectiveWorkGenresCombineDirectAndInheritedAssignmentsOnceAndPageResults()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var inherited = await _bed.CreateAsync(new GenreDraft("Adventure"));
        var shared = await _bed.CreateAsync(new GenreDraft("Comedy"));
        var direct = await _bed.CreateAsync(new GenreDraft("Drama"));

        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new IntellectualPropertyGenreDraft(ipId, inherited)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new IntellectualPropertyGenreDraft(ipId, shared)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new WorkGenreDraft(workId, shared)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new WorkGenreDraft(workId, direct)));

        var firstPage = await _bed.ListEffectiveWorkGenresAsync(workId, new Flipper(1, 2));
        var secondPage = await _bed.ListEffectiveWorkGenresAsync(workId, new Flipper(2, 2));
        var assignments = await _bed.ListIntellectualPropertyAssignmentsAsync(ipId);

        Assert.Equal(3, firstPage.Total);
        Assert.Single(secondPage.Results.GetOrElse([]));
        var genres = firstPage.Results.GetOrElse([]).Concat(secondPage.Results.GetOrElse([]));
        Assert.Equal(new[] { "Adventure", "Comedy", "Drama" }, genres.Select(genre => genre.Name));
        Assert.Equal(2, assignments.Total);
    }

    [Fact]
    public async Task EffectiveWorkGenresDoNotIncludeAssignmentsWhenParentIpIsHidden()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var genreId = await _bed.CreateAsync(new GenreDraft("Adventure"));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new IntellectualPropertyGenreDraft(ipId, genreId)));

        await using var context = _bed.Read();
        context.HiddenContentIds = [ipId];
        var result = await new FanSubGenreQueries(context).ListEffectiveWorkGenres(
            workId,
            new ListRequest(new Flipper(1, 10), None, None));

        Assert.Equal(0, result.Total);
        Assert.Empty(result.Results.GetOrElse([]));
    }

    [Fact]
    public async Task AssignmentFiltersApplyBeforePagingOnSqlite()
    {
        var (propertyId, workId) = await _bed.CreateOwnerChainAsync();
        await using var context = _bed.Read();
        await VerifyAssignmentFilters(context, propertyId, workId);
        context.HiddenContentIds = [propertyId];
        var queries = new FanSubGenreQueries(context);
        var filter = new ListRequest(new Flipper(1, 10), Some("filter"), Some("A"));
        Assert.Equal(0, (await queries.ListIntellectualPropertyAssignments(propertyId, filter)).Total);
        Assert.Equal(0, (await queries.ListWorkAssignments(workId, filter)).Total);
        Assert.Equal(0, (await queries.ListEffectiveWorkGenres(workId, filter)).Total);
    }

    internal static async Task VerifyAssignmentFilters(IFanSubContext context, Guid propertyId, Guid workId)
    {
        var genreCommands = new GenreCommands(context);
        var propertyCommands = new IntellectualPropertyGenreCommands(context);
        var workCommands = new WorkGenreCommands(context);
        var ids = new Dictionary<string, Guid>();
        foreach (var name in new[] { "Alpha", "Amber", "Aster", "Azure", "Beta", "9 Lives" })
        {
            var created = Assert.IsType<VersionedSaveResult.Saved>(await genreCommands.Create(new GenreDraft(name + " Filter")));
            ids[name] = created.Id.Key;
        }
        foreach (var name in new[] { "Alpha", "Aster", "Azure", "Beta", "9 Lives" })
        {
            Assert.IsType<VersionedSaveResult.Saved>(
                await propertyCommands.Create(new IntellectualPropertyGenreDraft(propertyId, ids[name])));
        }
        foreach (var name in new[] { "Alpha", "Amber", "Aster", "Beta", "9 Lives" })
        {
            Assert.IsType<VersionedSaveResult.Saved>(
                await workCommands.Create(new WorkGenreDraft(workId, ids[name])));
        }

        var queries = new FanSubGenreQueries(context);
        var request = new ListRequest(new Flipper(2, 1), Some(" FILTer "), Some("A"));
        var property = await queries.ListIntellectualPropertyAssignments(propertyId, request);
        var work = await queries.ListWorkAssignments(workId, request);
        var effective = await queries.ListEffectiveWorkGenres(workId, request);
        Assert.Equal(3, property.Total);
        Assert.Equal("Aster Filter", Assert.Single(property.Results.GetOrElse([])).GenreName);
        Assert.Equal(3, work.Total);
        Assert.Equal("Amber Filter", Assert.Single(work.Results.GetOrElse([])).GenreName);
        Assert.Equal(4, effective.Total);
        Assert.Equal("Amber Filter", Assert.Single(effective.Results.GetOrElse([])).Name);

        var other = new ListRequest(new Flipper(1, 10), Some("lIvEs"), Some("#"));
        Assert.Equal("9 Lives Filter", Assert.Single(
            (await queries.ListIntellectualPropertyAssignments(propertyId, other)).Results.GetOrElse([])).GenreName);
        Assert.Equal("9 Lives Filter", Assert.Single(
            (await queries.ListWorkAssignments(workId, other)).Results.GetOrElse([])).GenreName);
        Assert.Equal("9 Lives Filter", Assert.Single(
            (await queries.ListEffectiveWorkGenres(workId, other)).Results.GetOrElse([])).Name);
        var noMatch = new ListRequest(new Flipper(1, 10), Some("beta"), Some("A"));
        Assert.Equal(0, (await queries.ListEffectiveWorkGenres(workId, noMatch)).Total);
        Assert.Equal(0, (await queries.ListWorkAssignments(workId, noMatch)).Total);
        Assert.Equal(0, (await queries.ListIntellectualPropertyAssignments(propertyId, noMatch)).Total);
        Assert.True(await genreCommands.Delete(ids["Aster"]));
        Assert.Equal(2, (await queries.ListWorkAssignments(workId, request)).Total);
        Assert.Equal(3, (await queries.ListEffectiveWorkGenres(workId, request)).Total);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HardDeletingAGenreWithAssignmentHistoryIsRejected(bool propertyAssignment)
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var genreId = await _bed.CreateAsync(new GenreDraft("Adventure"));
        var saved = propertyAssignment
            ? await _bed.SaveAsync(new IntellectualPropertyGenreDraft(ipId, genreId))
            : await _bed.SaveAsync(new WorkGenreDraft(workId, genreId));
        Assert.IsType<VersionedSaveResult.Saved>(saved);

        var deleted = await _bed.WithCommandsAsync<GenreDraft, bool>(
            commands => commands.Delete(genreId));
        var hardDelete = await _bed.WithCommandsAsync<GenreDraft, HardDeleteResult>(
            commands => commands.HardDelete(genreId));

        Assert.True(deleted);
        Assert.Equal(HardDeleteResult.Rejected, hardDelete);
    }

    [Fact]
    public async Task ReplacedPropertyGenreCannotBeRestoredButDeletedHistoryCanBeRemoved()
    {
        var (ipId, _) = await _bed.CreateOwnerChainAsync();
        var genreId = await _bed.CreateAsync(new GenreDraft("Replacement"));
        var draft = new IntellectualPropertyGenreDraft(ipId, genreId);
        var original = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(draft));
        Assert.True(await _bed.WithCommandsAsync<IntellectualPropertyGenreDraft, bool>(
            commands => commands.Delete(original.Id.Key)));
        var replacement = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(draft));
        Assert.False(await _bed.WithCommandsAsync<IntellectualPropertyGenreDraft, bool>(
            commands => commands.Restore(original.Id.Key)));

        await using var context = _bed.Write();
        using (context.SoftDelete.IncludeDeleted())
        {
            var commands = new IntellectualPropertyGenreCommands(context);
            Assert.Equal(HardDeleteResult.Rejected, await commands.HardDelete(replacement.Id.Key));
            Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(original.Id.Key));
        }
        Assert.True(await context.IntellectualPropertyGenres.AsNoTracking().OfKey(replacement.Id.Key).AnyAsync());
        Assert.False(await context.IntellectualPropertyGenres.IgnoreQueryFilters().OfKey(original.Id.Key).AnyAsync());
    }

    [Fact]
    public async Task HardDeletingAWorkUnitWithReleaseHistoryIsRejected()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var release = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new ReleaseDraft(unitId, "en-US", "Translation draft")));
        Assert.True(await _bed.WithCommandsAsync<ReleaseDraft, bool>(
            commands => commands.Delete(release.Id.Key)));
        Assert.True(await _bed.WithCommandsAsync<WorkUnitDraft, bool>(
            commands => commands.Delete(unitId)));

        var hardDelete = await _bed.WithCommandsAsync<WorkUnitDraft, HardDeleteResult>(
            commands => commands.HardDelete(unitId));

        Assert.Equal(HardDeleteResult.Rejected, hardDelete);
    }

    [Fact]
    public async Task WorkUnitManagementLifecycleUsesObservedTokensAndVisibleOwners()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var active = Assert.Single((await _bed.ListWorkUnitsAsync(
            workId, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(0, active.LifecycleToken);

        Assert.Equal(VersionedLifecycleResult.Rejected,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(unitId, active.Version, active.LifecycleToken),
                hiddenContentId: ipId));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(unitId, active.Version, active.LifecycleToken)));

        var deleted = Assert.Single((await _bed.ListWorkUnitsAsync(
            workId, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.True(deleted.IsDeleted);
        Assert.Equal(1, deleted.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.RestoreObserved(unitId, deleted.Version, active.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.RestoreObserved(unitId, deleted.Version, deleted.LifecycleToken),
                hiddenContentId: workId));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.RestoreObserved(unitId, deleted.Version, deleted.LifecycleToken)));

        var restored = Assert.Single((await _bed.ListWorkUnitsAsync(
            workId, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restored.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(unitId, restored.Version, deleted.LifecycleToken)));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.DeleteObserved(unitId, restored.Version, restored.LifecycleToken)));

        var deletedAgain = Assert.Single((await _bed.ListWorkUnitsAsync(
            workId, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(3, deletedAgain.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.HardDeleteObserved(unitId, deletedAgain.Version, deletedAgain.LifecycleToken),
                hiddenContentId: ipId));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await _bed.WithCommandsAsync<WorkUnitDraft, VersionedLifecycleResult>(
                commands => commands.HardDeleteObserved(unitId, deletedAgain.Version, deletedAgain.LifecycleToken)));
        Assert.Empty((await _bed.ListWorkUnitsAsync(
            workId, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
    }

    [Fact]
    public async Task CatalogCommandsValidateOwnerChainsAndPositionConstraints()
    {
        var ipId = await _bed.CreateAsync(
            new IntellectualPropertyDraft("Example property", "Description"));
        var workId = await _bed.CreateAsync(
            new WorkDraft("Example work", "Description", WorkKind.AnimeSeries, ipId));

        var unknownWork = await _bed.SaveAsync(
            new WorkDraft("Unknown", string.Empty, WorkKind.Manga, Guid.NewGuid()));
        var unitId = await _bed.CreateAsync(
            new WorkUnitDraft("Episode 1", 1, workId));
        var duplicateUnit = await _bed.SaveAsync(
            new WorkUnitDraft("Episode 1 alternate", 1, workId));
        var units = await _bed.ListWorkUnitsAsync(workId);

        Assert.Equal(FanSubRejections.UnknownReference, Rejection(unknownWork));
        Assert.Equal(FanSubRejections.DuplicateWorkUnit, Rejection(duplicateUnit));
        Assert.Equal(FanSubRejections.InvalidRelationship, Rejection(
            await _bed.SaveAsync(new WorkRelationshipDraft(workId, workId, WorkRelationshipKind.Related))));
        Assert.NotEqual(Guid.Empty, ipId);
        Assert.Equal(unitId, Assert.Single(units.Results.GetOrElse([])).Id);
    }

    [Fact]
    public async Task ReleaseCommandsValidateTheOwnerChainAndWriteDraftChildren()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(
            new WorkUnitDraft("Episode 1", 1, workId));

        var releaseSaved = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.SaveAsync(new ReleaseDraft(unitId, "en-US", "Translation draft")));
        var duplicateRelease = await _bed.SaveAsync(
            new ReleaseDraft(unitId, "en-US", "Duplicate"));
        var checklistSaved = await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(
                releaseSaved.Id.Key,
                releaseSaved.Id.Version,
                "Translate dialogue",
                "en-US",
                false));
        var creditSaved = await _bed.SaveAsync(
            new ReleaseCreditDraft(
                releaseSaved.Id.Key,
                releaseSaved.Id.Version,
                ipId,
                "Example translator",
                "Translator",
                ReleaseCreditScope.IntellectualProperty));
        var unrelatedIp = await _bed.CreateAsync(new IntellectualPropertyDraft("Unrelated", string.Empty));
        var misplacedCredit = await _bed.SaveAsync(
            new ReleaseCreditDraft(
                releaseSaved.Id.Key,
                releaseSaved.Id.Version,
                unrelatedIp,
                "Translator",
                "Translation",
                ReleaseCreditScope.IntellectualProperty));

        Assert.Equal(FanSubRejections.DuplicateRelease, Rejection(duplicateRelease));
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(misplacedCredit));
        Assert.IsType<VersionedSaveResult.Saved>(checklistSaved);
        Assert.IsType<VersionedSaveResult.Saved>(creditSaved);
    }

    [Fact]
    public async Task TeamUploadsAreScopedToParticipatingDraftsAndApprovedAccountLinks()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Page Upload Team",
            "PAGEUPLOAD",
            ImmutableArray.Create("Translator"),
            None,
            "Translation team",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));

        var legacyAccountId = Guid.NewGuid();
        var firstUpload = Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            legacyAccountId,
            "01.png",
            TestImages.Png(16, 16)));
        Assert.Equal(0, firstUpload.Page.Position);

        var linkedAccountId = Guid.NewGuid();
        var requested = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.RequestLink(teamId, 1, 0, linkedAccountId, linkedAccountId)));
        var approved = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.Review(
                    requested.Id.Key,
                    requested.Id.Version,
                    Guid.NewGuid(),
                    FanSubTeamMemberAccountLinkDecision.Approve,
                    None)));

        var blockedUpload = await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            legacyAccountId,
            "blocked.png",
            TestImages.Png(16, 16));
        var linkedUpload = Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            linkedAccountId,
            "02.png",
            TestImages.Png(16, 16)));
        var pages = await _bed.ListReleasePagesAsync(releaseId, 1);
        var secondVersion = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(
                commands => commands.Update(releaseId, 1, new ReleaseDraft(unitId, "en-US", "Edited"))));
        var carriedPages = await _bed.ListReleasePagesAsync(releaseId, 2);
        var staleUpload = await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            linkedAccountId,
            "stale.png",
            TestImages.Png(16, 16));
        var unsupportedUpload = await _bed.UploadPageAsync(
            releaseId,
            2,
            teamId,
            linkedAccountId,
            "unsupported.png",
            "not an image"u8.ToArray());

        Assert.IsType<VersionedSaveResult.NotFound>(
            Assert.IsType<ReleasePageUploadResult.Failed>(blockedUpload).Result);
        Assert.Equal(1, linkedUpload.Page.Position);
        Assert.Equal(2, pages.Match(() => 0, found => found.Count));
        Assert.Equal(2, secondVersion.Id.Version);
        Assert.Equal(2, carriedPages.Match(() => 0, found => found.Count));
        Assert.Equal(
            new[] { firstUpload.Page.ImageId, linkedUpload.Page.ImageId },
            carriedPages.Match(() => [], found => found.Select(page => page.ImageId).ToArray()));
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            Assert.IsType<ReleasePageUploadResult.Failed>(staleUpload).Result);
        Assert.Equal(
            FanSubRejections.InvalidReleasePageImage,
            Rejection(Assert.IsType<ReleasePageUploadResult.Failed>(unsupportedUpload).Result));
        Assert.Contains(_bed.Files.Attached, item =>
            item.Type == FanSubFileTypes.ReleasePages
            && item.ParentId == releaseId
            && item.Keys.Contains(firstUpload.Page.ImageId));
        Assert.NotEqual(Guid.Empty, approved.Id.Key);
    }

    [Fact]
    public async Task WorkAssignmentDraftValidationRejectsInvalidOrStaleReferences()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Validation Team", "VALIDATION", ImmutableArray.Create("Member"), None, "Team", None));
        await using var context = _bed.Write();
        var commands = new WorkTeamAssignmentCommands(context);
        var valid = new WorkTeamAssignmentDraft(workId, teamId, 1);

        foreach (var invalid in new[]
                 {
                     valid with { WorkId = Guid.Empty },
                     valid with { TeamId = Guid.Empty },
                     valid with { TeamVersion = 0 }
                 })
        {
            Assert.Equal(FanSubRejections.InvalidWorkTeamAssignment, Rejection(await commands.Create(invalid)));
        }

        Assert.Equal(FanSubRejections.UnknownReference,
            Rejection(await commands.Create(valid with { WorkId = Guid.NewGuid() })));
        Assert.Equal(FanSubRejections.UnknownTeamProfileVersion,
            Rejection(await commands.Create(valid with { TeamVersion = 2 })));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(valid));
        Assert.Equal(FanSubRejections.DuplicateWorkTeamAssignment, Rejection(await commands.Create(valid)));
    }

    [Fact]
    public async Task WorkAssignmentsRequireCurrentMembersAndRevocationBlocksExistingDraftUploads()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var firstUnit = await _bed.CreateAsync(new WorkUnitDraft("Chapter 1", 1, workId));
        var secondUnit = await _bed.CreateAsync(new WorkUnitDraft("Chapter 2", 2, workId));
        var thirdUnit = await _bed.CreateAsync(new WorkUnitDraft("Chapter 3", 3, workId));
        var firstRelease = await _bed.CreateAsync(new ReleaseDraft(firstUnit, "en-US", "Draft 1"));
        var secondRelease = await _bed.CreateAsync(new ReleaseDraft(secondUnit, "en-US", "Draft 2"));
        var thirdRelease = await _bed.CreateAsync(new ReleaseDraft(thirdUnit, "en-US", "Draft 3"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Assigned Work Team",
            "ASSIGNEDWORK",
            ImmutableArray.Create("Translator A", "Translator B"),
            None,
            "Translation team",
            None));
        var unassignedTeamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Other Work Team",
            "OTHERWORK",
            ImmutableArray.Create("Translator"),
            None,
            "Another translation team",
            None));
        foreach (var releaseId in new[] { firstRelease, secondRelease, thirdRelease })
        {
            Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
                new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        }
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(firstRelease, 1, unassignedTeamId, 1)));

        var assignment = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithWorkTeamAssignmentCommandsAsync(commands =>
                commands.Assign(workId, teamId, 1)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await _bed.WithWorkTeamAssignmentCommandsAsync(commands =>
                commands.Assign(workId, teamId, 2)));
        var duplicate = await _bed.WithWorkTeamAssignmentCommandsAsync(commands =>
            commands.Assign(workId, teamId, 1));
        var assignments = await _bed.ListWorkTeamAssignmentsAsync(workId);
        Assert.Equal(FanSubRejections.DuplicateWorkTeamAssignment, Rejection(duplicate));
        Assert.Equal(teamId, Assert.Single(assignments).TeamId);
        Assert.Equal("Assigned Work Team", Assert.Single(assignments).TeamFullName);
        Assert.Equal(1, Assert.Single(assignments).TeamVersion);

        var firstAccountId = Guid.NewGuid();
        var secondAccountId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var firstAccountLink = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.AssignDirect(teamId, 1, 0, firstAccountId, managerId)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.AssignDirect(teamId, 1, 1, secondAccountId, managerId)));

        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(teamId, 1, new FanSubTeamDraft(
                "Updated Work Team",
                "ASSIGNEDWORK",
                ImmutableArray.Create("Translator B", "Translator A"),
                None,
                "Updated translation team",
                None))));

        Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            firstRelease,
            1,
            teamId,
            firstAccountId,
            "assigned.png",
            TestImages.Png(16, 16)));
        Assert.IsType<ReleasePageImportResult.Saved>(await _bed.ImportPagesAsync(
            secondRelease,
            1,
            teamId,
            firstAccountId,
            [new ReleasePageImportFile("import.png", TestImages.Png(16, 16))]));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.AddDeliveryFileAsync(
            firstRelease,
            teamId,
            firstAccountId,
            "assigned.srt",
            "captions"u8.ToArray()));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.AddDeliveryLinkAsync(
            firstRelease,
            teamId,
            firstAccountId,
            "Assigned download",
            "https://example.org/assigned"));
        Assert.IsType<VersionedSaveResult.NotFound>(
            Assert.IsType<ReleasePageUploadResult.Failed>(await _bed.UploadPageAsync(
                firstRelease,
                1,
                unassignedTeamId,
                Guid.NewGuid(),
                "unassigned.png",
                TestImages.Png(16, 16))).Result);
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.AddDeliveryFileAsync(
            firstRelease,
            unassignedTeamId,
            Guid.NewGuid(),
            "unassigned.srt",
            "captions"u8.ToArray()));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.AddDeliveryLinkAsync(
            firstRelease,
            unassignedTeamId,
            Guid.NewGuid(),
            "Unassigned download",
            "https://example.org/unassigned"));

        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.RemoveDirect(
                    teamId,
                    2,
                    firstAccountLink.Id.Key,
                    firstAccountLink.Id.Version,
                    managerId)));
        Assert.IsType<VersionedSaveResult.NotFound>(
            Assert.IsType<ReleasePageUploadResult.Failed>(await _bed.UploadPageAsync(
                firstRelease,
                1,
                teamId,
                firstAccountId,
                "revoked-member.png",
                TestImages.Png(16, 16))).Result);
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.AddDeliveryFileAsync(
            firstRelease,
            teamId,
            firstAccountId,
            "revoked-member.srt",
            "captions"u8.ToArray()));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.AddDeliveryLinkAsync(
            firstRelease,
            teamId,
            firstAccountId,
            "Revoked download",
            "https://example.org/revoked"));
        Assert.IsType<VersionedSaveResult.NotFound>(
            Assert.IsType<ReleasePageImportResult.Failed>(await _bed.ImportPagesAsync(
                thirdRelease,
                1,
                teamId,
                firstAccountId,
                [new ReleasePageImportFile("revoked-import.png", TestImages.Png(16, 16))])).Result);

        Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            firstRelease,
            1,
            teamId,
            secondAccountId,
            "still-assigned.png",
            TestImages.Png(16, 16)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await _bed.WithWorkTeamAssignmentCommandsAsync(commands =>
                commands.Remove(workId, assignment.Id.Key, assignment.Id.Version + 1)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithWorkTeamAssignmentCommandsAsync(commands =>
            commands.Remove(workId, assignment.Id.Key, assignment.Id.Version)));
        Assert.IsType<VersionedSaveResult.NotFound>(
            Assert.IsType<ReleasePageUploadResult.Failed>(await _bed.UploadPageAsync(
                firstRelease,
                1,
                teamId,
                secondAccountId,
                "revoked-assignment.png",
                TestImages.Png(16, 16))).Result);
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.AddDeliveryFileAsync(
            firstRelease,
            teamId,
            secondAccountId,
            "revoked-assignment.srt",
            "captions"u8.ToArray()));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.AddDeliveryLinkAsync(
            firstRelease,
            teamId,
            secondAccountId,
            "Revoked assignment download",
            "https://example.org/revoked-assignment"));
    }

    [Fact]
    public async Task WorkAssignmentListingKeepsDeletedTeamsVisibleForRemoval()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Deleted Assigned Team",
            "DELETEDASSIGNED",
            ImmutableArray.Create("Translator"),
            None,
            "Translation team",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithWorkTeamAssignmentCommandsAsync(commands =>
                commands.Assign(workId, teamId, 1)));

        Assert.True(await _bed.WithCommandsAsync<FanSubTeamDraft, bool>(commands => commands.Delete(teamId)));

        var assignment = Assert.Single(await _bed.ListWorkTeamAssignmentsAsync(workId));
        Assert.Equal(teamId, assignment.TeamId);
        Assert.True(assignment.TeamIsDeleted);
    }

    [Fact]
    public async Task WorkAssignmentRejectsInvalidOrMismatchedReferencesWithoutRemovingExistingAssignment()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Assignment Team", "ASSIGN", ImmutableArray.Create("Translator"), None, "Translation team", None));
        foreach (var (work, team, version) in new[]
                 {
                     (Guid.Empty, teamId, 1L), (workId, Guid.Empty, 1L), (workId, teamId, 0L)
                 })
        {
            var result = await _bed.WithWorkTeamAssignmentCommandsAsync(commands => commands.Assign(work, team, version));
            Assert.Equal(FanSubRejections.InvalidWorkTeamAssignment, Rejection(result));
        }

        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.WithWorkTeamAssignmentCommandsAsync(
            commands => commands.Assign(Guid.NewGuid(), teamId, 1)));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.WithWorkTeamAssignmentCommandsAsync(
            commands => commands.Assign(workId, Guid.NewGuid(), 1)));
        var assignment = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithWorkTeamAssignmentCommandsAsync(
            commands => commands.Assign(workId, teamId, 1)));

        foreach (var (work, id, version) in new[]
                 {
                     (Guid.Empty, assignment.Id.Key, 1L), (workId, Guid.Empty, 1L),
                     (workId, assignment.Id.Key, 0L), (Guid.NewGuid(), assignment.Id.Key, 1L),
                     (workId, Guid.NewGuid(), 1L)
                 })
        {
            Assert.IsType<VersionedSaveResult.NotFound>(await _bed.WithWorkTeamAssignmentCommandsAsync(
                commands => commands.Remove(work, id, version)));
        }
        Assert.Equal(assignment.Id.Key, Assert.Single(await _bed.ListWorkTeamAssignmentsAsync(workId)).Id);
    }

    [Fact]
    public async Task TeamAccountRequestsNotifyModeratorsAndTheCorrectRequester()
    {
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Account Review Team", "ACCOUNTREVIEW", ImmutableArray.Create("Translator"),
            None, "Translation team", None));
        var requester = Guid.NewGuid();
        var removalRequester = Guid.NewGuid();
        var reviewer = Guid.NewGuid();
        var pending = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RequestLink(teamId, 1, 0, requester, requester)));
        await using (var context = _bed.Read())
        {
            var notice = Assert.Single(await new NotificationStore(context).Candidates(requester),
                item => item.EventKey == $"account-link:{pending.Id.Key}:1");
            Assert.Equal("fansub.notifications.accountLinkPending", notice.TitleKey);
            var message = new ModuleNotification(notice.ModuleKey, notice.EventKey, notice.TitleKey,
                notice.Link, None, Some(FanSubModuleNames.TeamMemberAccountModerationGrant));
            var access = new FanSubNotificationAccess(context);
            Assert.True(await access.CanReadForUser(reviewer, message, default));
            Assert.False(await access.CanReadForUser(reviewer, message with { RecipientId = Some(reviewer) }, default));
            Assert.False(await access.CanReadForUser(reviewer, message with { RequiredGrant = None }, default));
            Assert.False(await access.CanReadForUser(reviewer, message with { EventKey = $"account-link:{pending.Id.Key}:2" }, default));
        }
        var approved = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.Review(pending.Id.Key, 1, reviewer, FanSubTeamMemberAccountLinkDecision.Approve, None)));
        await using (var context = _bed.Read())
        {
            var rows = await new NotificationStore(context).Candidates(requester);
            var notice = Assert.Single(rows, item => item.EventKey == $"account-link:{pending.Id.Key}:2");
            Assert.Equal("fansub.notifications.accountLinkApproved", notice.TitleKey);
            var message = new ModuleNotification(notice.ModuleKey, notice.EventKey, notice.TitleKey,
                notice.Link, Some(requester), Some(FanSubModuleNames.TeamWriteGrant));
            var access = new FanSubNotificationAccess(context);
            Assert.True(await access.CanReadForUser(requester, message, default));
            Assert.False(await access.CanReadForUser(reviewer, message, default));
            Assert.False(await access.CanReadForUser(requester, message with { RequiredGrant = None }, default));
            Assert.False(await access.CanReadForUser(requester, message with { RecipientId = Some(reviewer) }, default));
            Assert.False(await access.CanReadForUser(reviewer, new ModuleNotification(
                notice.ModuleKey, $"account-link:{pending.Id.Key}:1", "fansub.notifications.accountLinkPending",
                "#/manage/fansub/team-member-account-links", None,
                Some(FanSubModuleNames.TeamMemberAccountModerationGrant)), default));
        }
        var removal = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RequestRemoval(pending.Id.Key, approved.Id.Version, removalRequester)));
        await using (var context = _bed.Read())
        {
            var notice = Assert.Single(await new NotificationStore(context).Candidates(reviewer),
                item => item.EventKey == $"account-link:{pending.Id.Key}:3");
            Assert.Equal("fansub.notifications.accountRemovalPending", notice.TitleKey);
            Assert.True(await new FanSubNotificationAccess(context).CanReadForUser(reviewer,
                new ModuleNotification(notice.ModuleKey, notice.EventKey, notice.TitleKey, notice.Link,
                    None, Some(FanSubModuleNames.TeamMemberAccountModerationGrant)), default));
        }
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.Review(pending.Id.Key, removal.Id.Version, reviewer,
                FanSubTeamMemberAccountLinkDecision.Reject, None)));
        await using var verify = _bed.Read();
        var removalNotice = Assert.Single(await new NotificationStore(verify).Candidates(removalRequester),
            item => item.EventKey == $"account-link:{pending.Id.Key}:4");
        Assert.Equal("fansub.notifications.accountRemovalRejected", removalNotice.TitleKey);
        Assert.DoesNotContain(await new NotificationStore(verify).Candidates(requester),
            item => item.EventKey == removalNotice.EventKey);
        var removalMessage = new ModuleNotification(removalNotice.ModuleKey, removalNotice.EventKey, removalNotice.TitleKey,
            removalNotice.Link, Some(removalRequester), Some(FanSubModuleNames.TeamWriteGrant));
        var finalAccess = new FanSubNotificationAccess(verify);
        Assert.True(await finalAccess.CanReadForUser(removalRequester, removalMessage, default));
        Assert.False(await finalAccess.CanReadForUser(requester,
            removalMessage with { RecipientId = Some(requester) }, default));
        Assert.False(await finalAccess.CanReadForUser(removalRequester,
            removalMessage with { EventKey = $"account-link:{Guid.NewGuid()}:4" }, default));
    }

    [Fact]
    public async Task TeamAccountReviewRejectsStaleInvalidAndRepeatedDecisions()
    {
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Review Guards", "REVIEWGUARDS", ImmutableArray.Create("Translator"), None, "Team", None));
        var accountId = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();
        var pending = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RequestLink(teamId, 1, 0, accountId, accountId)));
        async Task<VersionedSaveResult> Review(Guid id, long version, Guid reviewer,
            FanSubTeamMemberAccountLinkDecision decision, Option<string> note) =>
            await _bed.WithTeamAccountLinkCommandsAsync(commands => commands.Review(id, version, reviewer, decision, note));

        Assert.IsType<VersionedSaveResult.NotFound>(await Review(Guid.NewGuid(), 1, reviewerId, FanSubTeamMemberAccountLinkDecision.Approve, None));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await Review(pending.Id.Key, 2, reviewerId, FanSubTeamMemberAccountLinkDecision.Approve, None));
        Assert.Equal(FanSubRejections.InvalidTeamMemberAccountLinkDecision, Rejection(
            await Review(pending.Id.Key, 1, Guid.Empty, FanSubTeamMemberAccountLinkDecision.Approve, None)));
        Assert.Equal(FanSubRejections.InvalidTeamMemberAccountLinkDecision, Rejection(
            await Review(pending.Id.Key, 1, reviewerId, (FanSubTeamMemberAccountLinkDecision)99, None)));
        Assert.Equal(FanSubRejections.InvalidTeamMemberAccountLinkDecision, Rejection(
            await Review(pending.Id.Key, 1, reviewerId, FanSubTeamMemberAccountLinkDecision.Reject,
                Some(new string('x', FanSubTeamMemberAccountLink.MaxDecisionNoteLength + 1)))));
        var approved = Assert.IsType<VersionedSaveResult.Saved>(
            await Review(pending.Id.Key, 1, reviewerId, FanSubTeamMemberAccountLinkDecision.Approve, Some("  accepted  ")));
        Assert.Equal(FanSubRejections.TeamMemberAccountLinkAlreadyReviewed, Rejection(
            await Review(pending.Id.Key, approved.Id.Version, reviewerId, FanSubTeamMemberAccountLinkDecision.Reject, None)));
        var removal = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RequestRemoval(pending.Id.Key, approved.Id.Version, accountId)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await Review(pending.Id.Key, removal.Id.Version, reviewerId, FanSubTeamMemberAccountLinkDecision.Approve, Some(" ")));
    }

    [Fact]
    public async Task TeamManagerAssignmentApprovesMatchingRequestWithoutLosingItsRequester()
    {
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Account Management Team",
            "ACCOUNTMANAGEMENT",
            ImmutableArray.Create("Translator"),
            None,
            "Translation team",
            None));
        var requesterId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var pending = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.RequestLink(teamId, 1, 0, requesterId, requesterId)));

        var approved = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.AssignDirect(teamId, 1, 0, requesterId, managerId)));

        Assert.Equal(pending.Id.Key, approved.Id.Key);
        Assert.Equal(2, approved.Id.Version);
        await using var context = _bed.Read();
        var link = (await new FanSubTeamMemberAccountLinkQueries(context).Find(pending.Id.Key))
            .Match(() => throw new InvalidOperationException("The assigned account link should remain available."),
                value => value);
        Assert.Equal(requesterId, link.RequestedBy);
        Assert.Equal(managerId, link.ReviewedBy.GetOrElse(Guid.Empty));
        Assert.Equal(FanSubTeamMemberAccountLinkStatus.Approved, link.Status);
    }

    [Fact]
    public async Task TeamAccountMutationsRejectStaleVersionsAndInvalidActors()
    {
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Account guards", "ACCOUNTGUARDS", ["Translator"], None, "Team", None));
        var accountId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        Assert.IsType<VersionedSaveResult.VersionConflict>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.AssignDirect(teamId, 2, 0, accountId, managerId)));
        var pending = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RequestLink(teamId, 1, 0, accountId, accountId)));
        Assert.Equal(FanSubRejections.InvalidTeamMemberAccountLink, Rejection(
            await _bed.WithTeamAccountLinkCommandsAsync(commands => commands.RequestRemoval(pending.Id.Key, 1, accountId))));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RemoveDirect(teamId, 1, pending.Id.Key, 2, managerId)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RemoveDirect(teamId, 2, pending.Id.Key, 1, managerId)));
        Assert.Equal(FanSubRejections.TeamMemberAccountLinkAlreadyReviewed, Rejection(
            await _bed.WithTeamAccountLinkCommandsAsync(
                commands => commands.RemoveDirect(teamId, 1, pending.Id.Key, 1, Guid.Empty))));

        var approved = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.AssignDirect(teamId, 1, 0, accountId, managerId)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RequestRemoval(pending.Id.Key, 1, accountId)));
        Assert.Equal(FanSubRejections.InvalidTeamMemberAccountLink, Rejection(
            await _bed.WithTeamAccountLinkCommandsAsync(
                commands => commands.RequestRemoval(pending.Id.Key, approved.Id.Version, Guid.Empty))));
        var removed = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RemoveDirect(teamId, 1, pending.Id.Key, approved.Id.Version, managerId)));
        Assert.Equal(FanSubRejections.TeamMemberAccountLinkAlreadyReviewed, Rejection(
            await _bed.WithTeamAccountLinkCommandsAsync(
                commands => commands.RemoveDirect(teamId, 1, pending.Id.Key, removed.Id.Version, managerId))));
        Assert.True(await _bed.WithCommandsAsync<FanSubTeamDraft, bool>(commands => commands.Delete(teamId)));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RemoveDirect(teamId, 1, pending.Id.Key, removed.Id.Version, managerId)));
    }

    [Fact]
    public async Task CurrentTeamMembershipFollowsRosterReorderingAndNewAssignmentsSupersedeOldOnes()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Roster team", "ROSTER", ["Alice", "Bob"], None, "A team", None));
        var oldAccount = Guid.NewGuid();
        var newAccount = Guid.NewGuid();
        var manager = Guid.NewGuid();
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.AssignDirect(teamId, 1, 0, oldAccount, manager)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithWorkTeamAssignmentCommandsAsync(
            commands => commands.Assign(workId, teamId, 1)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(teamId, 1, new FanSubTeamDraft(
                "Roster team", "ROSTER", ["Bob", "ALICE"], None, "A team", None))));

        await using (var context = _bed.Read())
        {
            var queries = new FanSubTeamMemberAccountLinkQueries(context);
            Assert.Equal(new CurrentTeamMemberAccountLink(oldAccount, 1),
                Assert.Single(await queries.ListCurrentTeamMemberAccountLinks(teamId, 2)));
            Assert.True(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 1, oldAccount));
        }

        var replacement = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.AssignDirect(teamId, 2, 1, newAccount, manager)));
        await using (var context = _bed.Read())
        {
            var queries = new FanSubTeamMemberAccountLinkQueries(context);
            Assert.Equal(new CurrentTeamMemberAccountLink(newAccount, 1),
                Assert.Single(await queries.ListCurrentTeamMemberAccountLinks(teamId, 2)));
            Assert.False(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 1, oldAccount));
            Assert.True(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 1, newAccount));
        }
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RemoveDirect(teamId, 2, replacement.Id.Key, replacement.Id.Version, manager)));
        await using var read = _bed.Read();
        var afterRemoval = new FanSubTeamMemberAccountLinkQueries(read);
        Assert.Empty(await afterRemoval.ListCurrentTeamMemberAccountLinks(teamId, 2));
        Assert.False(await afterRemoval.IsWorkUploaderAccountAllowed(workId, teamId, 1, oldAccount));
    }

    [Fact]
    public async Task CurrentMembershipSurvivesPendingRemovalButNotAnAbsentRosterVersion()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Roster history", "ROSTERHISTORY", ["Alice", "Bob"], None, "A team", None));
        var accountId = Guid.NewGuid();
        var link = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.AssignDirect(teamId, 1, 0, accountId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithWorkTeamAssignmentCommandsAsync(
            commands => commands.Assign(workId, teamId, 1)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.RequestRemoval(link.Id.Key, link.Id.Version, accountId)));

        await using (var context = _bed.Read())
        {
            var queries = new FanSubTeamMemberAccountLinkQueries(context);
            Assert.Empty(await queries.ListCurrentTeamMemberAccountLinks(Guid.Empty, 1));
            Assert.Empty(await queries.ListCurrentTeamMemberAccountLinks(teamId, 0));
            Assert.Empty(await queries.ListCurrentTeamMemberAccountLinks(teamId, 2));
            Assert.Equal(new CurrentTeamMemberAccountLink(accountId, 0),
                Assert.Single(await queries.ListCurrentTeamMemberAccountLinks(teamId, 1)));
            Assert.True(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 1, accountId));
        }

        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(teamId, 1, new FanSubTeamDraft(
                "Roster history", "ROSTERHISTORY", ["Bob"], None, "A team", None))));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(teamId, 2, new FanSubTeamDraft(
                "Roster history", "ROSTERHISTORY", ["Alice", "Bob"], None, "A team", None))));

        await using var read = _bed.Read();
        var afterReturn = new FanSubTeamMemberAccountLinkQueries(read);
        Assert.Empty(await afterReturn.ListCurrentTeamMemberAccountLinks(teamId, 2));
        Assert.Empty(await afterReturn.ListCurrentTeamMemberAccountLinks(teamId, 3));
        Assert.False(await afterReturn.IsWorkUploaderAccountAllowed(workId, teamId, 1, accountId));
    }

    [Fact]
    public async Task UploaderQueriesValidateInputsAndRequireManagedMembershipAfterAssignment()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Uploader team", "UPLOAD", ["Translator"], None, "A team", None));
        var accountId = Guid.NewGuid();
        await using (var context = _bed.Read())
        {
            var queries = new FanSubTeamMemberAccountLinkQueries(context);
            Assert.True((await queries.Find(Guid.NewGuid())).IsNone());
            Assert.False(await queries.IsUploaderAccountAllowed(Guid.Empty, 1, accountId));
            Assert.False(await queries.IsUploaderAccountAllowed(teamId, 0, accountId));
            Assert.False(await queries.IsUploaderAccountAllowed(teamId, 1, Guid.Empty));
            Assert.False(await queries.IsUploaderAccountAllowed(Guid.NewGuid(), 1, accountId));
            Assert.True(await queries.IsUploaderAccountAllowed(teamId, 1, accountId));
            Assert.False(await queries.IsWorkUploaderAccountAllowed(Guid.Empty, teamId, 1, accountId));
            Assert.False(await queries.IsWorkUploaderAccountAllowed(workId, Guid.Empty, 1, accountId));
            Assert.False(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 1, Guid.Empty));
            Assert.False(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 0, accountId));
            Assert.True(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 1, accountId));
        }
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithWorkTeamAssignmentCommandsAsync(
            commands => commands.Assign(workId, teamId, 1)));
        await using (var context = _bed.Read())
        {
            var queries = new FanSubTeamMemberAccountLinkQueries(context);
            Assert.False(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 1, accountId));
        }
        var link = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(
            commands => commands.AssignDirect(teamId, 1, 0, accountId, Guid.NewGuid())));
        await using (var context = _bed.Read())
        {
            var queries = new FanSubTeamMemberAccountLinkQueries(context);
            Assert.False((await queries.Find(link.Id.Key)).IsNone());
            Assert.True(await queries.IsUploaderAccountAllowed(teamId, 1, accountId));
            Assert.False(await queries.IsUploaderAccountAllowed(teamId, 1, Guid.NewGuid()));
            Assert.True(await queries.IsWorkUploaderAccountAllowed(workId, teamId, 1, accountId));
        }
    }

    [Fact]
    public async Task TeamManagerRemovalImmediatelyRevokesDraftUploaderAndPreservesLinkHistory()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Managed Upload Team",
            "MANAGEDUPLOAD",
            ImmutableArray.Create("Translator"),
            None,
            "Translation team",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));

        var managerId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var assigned = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.AssignDirect(teamId, 1, 0, accountId, managerId)));
        Assert.Equal(1, assigned.Id.Version);
        Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            accountId,
            "before-removal.png",
            TestImages.Png(16, 16)));

        var currentTeam = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(commands =>
                commands.Update(
                    teamId,
                    1,
                    new FanSubTeamDraft(
                        "Managed Upload Team",
                        "MANAGEDUPLOAD",
                        ImmutableArray.Create("Translator"),
                        None,
                        "Updated translation team",
                        None))));
        var currentAssignment = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.AssignDirect(teamId, currentTeam.Id.Version, 0, accountId, managerId)));
        await using (var linkListContext = _bed.Read())
        {
            var managedLinks = await new FanSubTeamMemberAccountLinkQueries(linkListContext)
                .ListForTeamManagement(teamId, new ListRequest(new Flipper(1, 20), None, None));
            var listed = managedLinks.Results.GetOrElse([]).ToArray();
            Assert.Equal(2, managedLinks.Total);
            Assert.Equal(new long[] { 2, 1 }, listed.Select(item => item.TeamVersion));
            Assert.Equal(new[] { "Translator", "Translator" }, listed.Select(item => item.MemberName));
        }
        var removed = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.RemoveDirect(
                    teamId,
                    currentTeam.Id.Version,
                    currentAssignment.Id.Key,
                    currentAssignment.Id.Version,
                    managerId)));
        Assert.Equal(2, removed.Id.Version);
        var blockedUpload = await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            accountId,
            "after-removal.png",
            TestImages.Png(16, 16));
        Assert.IsType<VersionedSaveResult.NotFound>(
            Assert.IsType<ReleasePageUploadResult.Failed>(blockedUpload).Result);

        await using var context = _bed.Read();
        var queries = new FanSubTeamMemberAccountLinkQueries(context);
        var link = (await queries.Find(assigned.Id.Key))
            .Match(() => throw new InvalidOperationException("The removed account link should remain available."),
                value => value);
        var currentLink = (await queries.Find(currentAssignment.Id.Key))
            .Match(() => throw new InvalidOperationException("The current account link should remain available."),
                value => value);
        Assert.Equal(FanSubTeamMemberAccountLinkStatus.Removed, link.Status);
        Assert.Equal(2, link.Version);
        Assert.Equal(FanSubTeamMemberAccountLinkStatus.Removed, currentLink.Status);
        Assert.Equal(managerId, link.ReviewedBy.GetOrElse(Guid.Empty));
        Assert.Contains("directly", link.DecisionNote.GetOrElse(string.Empty), StringComparison.OrdinalIgnoreCase);
        Assert.False(await queries.IsUploaderAccountAllowed(teamId, 1, Guid.NewGuid()));

        var history = await context.FanSubTeamMemberAccountLinks
            .IgnoreQueryFilters()
            .Where(item => EF.Property<Guid>(item, VersionedColumns.Key) == assigned.Id.Key
                           || EF.Property<Guid>(item, VersionedColumns.Key) == currentAssignment.Id.Key)
            .OrderBy(item => EF.Property<long>(item, VersionedColumns.Version))
            .Select(item => new
            {
                Id = EF.Property<Guid>(item, VersionedColumns.Key),
                Version = EF.Property<long>(item, VersionedColumns.Version),
                item.Status
            })
            .ToArrayAsync();
        Assert.Equal(4, history.Length);
        Assert.All(
            new[] { assigned.Id.Key, currentAssignment.Id.Key },
            id => Assert.Equal(
                new[] { 1L, 2L },
                history.Where(item => item.Id == id).Select(item => item.Version)));
        Assert.All(
            history,
            item => Assert.Equal(
                item.Version == 1
                    ? FanSubTeamMemberAccountLinkStatus.Approved
                    : FanSubTeamMemberAccountLinkStatus.Removed,
                item.Status));
    }

    [Fact]
    public async Task InactiveMembershipBlocksTeamActionsAndDoesNotResurrectAfterReactivation()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Inactive Member Team",
            "INACTIVEMEMBER",
            ["Translator"],
            None,
            "Translation team",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        var accountId = Guid.NewGuid();
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.AssignDirect(teamId, 1, 0, accountId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithWorkTeamAssignmentCommandsAsync(commands =>
                commands.Assign(workId, teamId, 1)));
        var updatedTeam = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(commands =>
                commands.Update(teamId, 1, new FanSubTeamDraft(
                    "Inactive Member Team",
                    "INACTIVEMEMBER",
                    ["translator"],
                    None,
                    "Translation team",
                    None,
                    [FanSubTeamMemberStatus.Inactive]))));

        await using (var context = _bed.Read())
        {
            var queries = new FanSubTeamMemberAccountLinkQueries(context);
            Assert.False(await queries.IsWorkUploaderAccountAllowed(workId, teamId, updatedTeam.Id.Version, accountId));
        }

        Assert.IsType<VersionedSaveResult.NotFound>(
            Assert.IsType<ReleasePageUploadResult.Failed>(await _bed.UploadPageAsync(
                releaseId,
                1,
                teamId,
                accountId,
                "inactive-member.png",
                TestImages.Png(16, 16))).Result);
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.AddDeliveryFileAsync(
            releaseId,
            teamId,
            accountId,
            "inactive-member.srt",
            "captions"u8.ToArray()));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.AddDeliveryLinkAsync(
            releaseId,
            teamId,
            accountId,
            "Inactive member download",
            "https://example.org/inactive-member"));

        await using (var context = _bed.Write())
        {
            var completion = new FanSubReleaseCompletionCommands(
                context,
                new FanSubReleaseSubmissionCommands(context, TimeProvider.System, new NotificationStore(context)),
                new ReleaseCommands(context, _bed.Files, new NotificationStore(context)));
            Assert.False(await completion.CanPublishImmediately(releaseId, 1, accountId, true));
            var completed = await completion.Complete(
                releaseId, 1, teamId, accountId, true, 1024, 1024);
            Assert.False(completed.Published);
            Assert.IsType<VersionedSaveResult.Saved>(completed.Result);
            var publication = await completion.PublishSubmitted(
                releaseId, 1, accountId, true, 1024, 1024);
            Assert.Equal(
                FanSubRejections.ReleaseSubmissionNotApproved,
                Assert.IsType<VersionedSaveResult.Rejected>(publication).Reason);
        }

        var reactivatedTeam = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(commands =>
                commands.Update(teamId, updatedTeam.Id.Version, new FanSubTeamDraft(
                    "Inactive Member Team",
                    "INACTIVEMEMBER",
                    ["TRANSLATOR"],
                    None,
                    "Translation team",
                    None,
                    [FanSubTeamMemberStatus.Active]))));
        await using (var context = _bed.Read())
        {
            var queries = new FanSubTeamMemberAccountLinkQueries(context);
            Assert.False(await queries.IsWorkUploaderAccountAllowed(
                workId, teamId, reactivatedTeam.Id.Version, accountId));
        }
    }

    [Fact]
    public async Task PageZipImportsRequireAnEmptyDraftAndReorderingRequiresACompleteCurrentPermutation()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Import Team",
            "IMPORT",
            ImmutableArray.Create("Translator"),
            None,
            "Translation team",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));

        var accountId = Guid.NewGuid();
        var pages = new[]
        {
            new ReleasePageImportFile("01.png", TestImages.Png(16, 16)),
            new ReleasePageImportFile("02.png", TestImages.Png(24, 24))
        };
        var invalidImageImport = await _bed.ImportPagesAsync(
            releaseId,
            1,
            teamId,
            accountId,
            [
                new ReleasePageImportFile("03.png", TestImages.Png(16, 16)),
                new ReleasePageImportFile("04.png", "not an image"u8.ToArray())
            ]);
        var pagesAfterInvalidImport = await _bed.ListReleasePagesAsync(releaseId, 1);
        var attachmentsAfterInvalidImport = _bed.Files.Attached.Count;
        var imported = Assert.IsType<ReleasePageImportResult.Saved>(
            await _bed.ImportPagesAsync(releaseId, 1, teamId, accountId, pages));
        var attachmentsBeforeDuplicateImport = _bed.Files.Attached.Count;
        var duplicateImport = Assert.IsType<ReleasePageImportResult.Failed>(
            await _bed.ImportPagesAsync(releaseId, 1, teamId, accountId, pages));
        var invalidOrder = await _bed.ReorderReleasePagesAsync(
            releaseId,
            1,
            [new ReleasePageOrderItem(imported.Pages[0].Id, imported.Pages[0].Version)]);
        var staleOrder = await _bed.ReorderReleasePagesAsync(
            releaseId,
            2,
            imported.Pages.Select(page => new ReleasePageOrderItem(page.Id, page.Version)).ToArray());
        var reversedPages = imported.Pages
            .Reverse()
            .Select(page => new ReleasePageOrderItem(page.Id, page.Version))
            .ToArray();
        var reordered = await _bed.ReorderReleasePagesAsync(releaseId, 1, reversedPages);
        var storedPages = await _bed.ListReleasePagesAsync(releaseId, 1);
        var staleReorder = await _bed.ReorderReleasePagesAsync(
            releaseId,
            1,
            imported.Pages.Select(page => new ReleasePageOrderItem(page.Id, page.Version)).ToArray());
        var legacyReorder = await _bed.ReorderReleasePagesLegacyAsync(
            releaseId,
            1,
            imported.Pages.Select(page => page.Id).ToArray());

        Assert.Equal(new[] { 0, 1 }, imported.Pages.Select(page => page.Position));
        Assert.Equal(0, pagesAfterInvalidImport.Match(() => -1, found => found.Count));
        Assert.Equal(0, attachmentsAfterInvalidImport);
        Assert.Equal(
            FanSubRejections.InvalidReleasePageImport,
            Rejection(duplicateImport.Result));
        Assert.Equal(attachmentsBeforeDuplicateImport, _bed.Files.Attached.Count);
        Assert.Equal(FanSubRejections.InvalidReleasePageOrder, Rejection(invalidOrder));
        Assert.IsType<VersionedSaveResult.VersionConflict>(staleOrder);
        Assert.IsType<VersionedSaveResult.Saved>(reordered);
        Assert.IsType<VersionedSaveResult.VersionConflict>(staleReorder);
        Assert.IsType<VersionedSaveResult.Saved>(legacyReorder);
        Assert.Equal(
            imported.Pages.Select(page => page.ImageId).Reverse(),
            storedPages.Match(() => [], found => found.Select(page => page.ImageId)));
        Assert.Equal(
            FanSubRejections.InvalidReleasePageImage,
            Rejection(Assert.IsType<ReleasePageImportResult.Failed>(invalidImageImport).Result));
        Assert.Equal(2, storedPages.Match(() => 0, found => found.Count));
    }

    [Fact]
    public async Task DraftPageDeletionCanBeRestoredAndHardDeleteCleansAnUnreferencedImage()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Page Delete Team",
            "PAGEDELETE",
            ImmutableArray.Create("Translator"),
            None,
            "Translation team",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        var uploaded = Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            Guid.NewGuid(),
            "01.png",
            TestImages.Png(16, 16)));

        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await _bed.DeleteReleasePageAsync(releaseId, 2, uploaded.Page.Id, uploaded.Page.Version));
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await _bed.DeleteReleasePageAsync(releaseId, 1, uploaded.Page.Id, uploaded.Page.Version + 1));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.DeleteReleasePageAsync(releaseId, 1, uploaded.Page.Id, uploaded.Page.Version));
        Assert.Empty((await _bed.ListReleasePagesAsync(releaseId, 1)).GetOrElse([]));

        var replacement = Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            Guid.NewGuid(),
            "01.png",
            TestImages.Png(16, 16)));
        var duplicateRestore = await _bed.RestoreReleasePageAsync(releaseId, 1, uploaded.Page.Id);
        Assert.Equal(
            FanSubRejections.DuplicateReleasePageFileName,
            Rejection(duplicateRestore));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.DeleteReleasePageAsync(releaseId, 1, replacement.Page.Id, replacement.Page.Version));
        Assert.Equal(
            HardDeleteResult.Deleted,
            await _bed.HardDeleteReleasePageAsync(releaseId, replacement.Page.Id));

        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.RestoreReleasePageAsync(releaseId, 1, uploaded.Page.Id));
        Assert.Single((await _bed.ListReleasePagesAsync(releaseId, 1)).GetOrElse([]));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.DeleteReleasePageAsync(releaseId, 1, uploaded.Page.Id, uploaded.Page.Version));
        Assert.Equal(
            HardDeleteResult.Deleted,
            await _bed.HardDeleteReleasePageAsync(releaseId, uploaded.Page.Id));
        Assert.True((await _bed.Files.OpenScoped(
            FanSubFileTypes.ReleasePages,
            releaseId,
            uploaded.Page.ImageId)).IsNone());

        var observedPage = Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            Guid.NewGuid(),
            "aba.png",
            TestImages.Png(16, 16)));
        var activePage = Assert.Single((await _bed.ListReleasePagesAsync(releaseId, 1)).GetOrElse([]),
            page => page.Id == observedPage.Page.Id);
        Assert.Equal(0, activePage.LifecycleToken);
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.DeleteReleasePageObservedAsync(
            releaseId, 1, activePage.Id, activePage.Version, activePage.LifecycleToken));
        var deletedPage = Assert.Single((await _bed.ListReleasePagesAsync(
            releaseId, 1, DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(1, deletedPage.LifecycleToken);
        Assert.IsType<VersionedSaveResult.VersionConflict>(await _bed.RestoreReleasePageObservedAsync(
            releaseId, 1, deletedPage.Id, deletedPage.Version, activePage.LifecycleToken));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.RestoreReleasePageObservedAsync(
            releaseId, 1, deletedPage.Id, deletedPage.Version, deletedPage.LifecycleToken));
        var restoredPage = Assert.Single((await _bed.ListReleasePagesAsync(releaseId, 1)).GetOrElse([]));
        Assert.Equal(2, restoredPage.LifecycleToken);
        Assert.IsType<VersionedSaveResult.VersionConflict>(await _bed.DeleteReleasePageObservedAsync(
            releaseId, 1, restoredPage.Id, restoredPage.Version, activePage.LifecycleToken));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.DeleteReleasePageObservedAsync(
            releaseId, 1, restoredPage.Id, restoredPage.Version, restoredPage.LifecycleToken));
        var latestDeletedPage = Assert.Single((await _bed.ListReleasePagesAsync(
            releaseId, 1, DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(3, latestDeletedPage.LifecycleToken);
        Assert.Equal(HardDeleteResult.Rejected, await _bed.HardDeleteReleasePageObservedAsync(
            releaseId, 1, latestDeletedPage.Id, latestDeletedPage.Version, restoredPage.LifecycleToken));
        Assert.Equal(HardDeleteResult.Deleted, await _bed.HardDeleteReleasePageObservedAsync(
            releaseId, 1, latestDeletedPage.Id, latestDeletedPage.Version, latestDeletedPage.LifecycleToken));
        Assert.True((await _bed.Files.OpenScoped(
            FanSubFileTypes.ReleasePages,
            releaseId,
            observedPage.Page.ImageId)).IsNone());

        var legacyPage = Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            Guid.NewGuid(),
            "02.png",
            TestImages.Png(16, 16)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.DeleteReleasePageLegacyAsync(releaseId, 1, legacyPage.Page.Id));
    }

    [Fact]
    public async Task ReaderKeepsServingTheLatestPublishedPagesWhileANewerDraftIsEdited()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Reader Team",
            "READER",
            ImmutableArray.Create("Translator"),
            None,
            "Translation team",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            Guid.NewGuid(),
            "01.png",
            TestImages.Png(16, 16)));
        Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            Guid.NewGuid(),
            "02.png",
            TestImages.Png(24, 24)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Proofread", "en-US", true)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseCreditDraft(releaseId, 1, ipId, "Translator", "Translation",
                ReleaseCreditScope.IntellectualProperty)));

        var submitted = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Submit(releaseId, 1, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Review(
                    submitted.Id.Key,
                    submitted.Id.Version,
                    Guid.NewGuid(),
                    FanSubReleaseSubmissionStatus.Approved,
                    None)));
        var published = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.PublishReleaseAsync(releaseId, 1, 10 * 1024 * 1024, 10 * 1024 * 1024));
        Assert.Equal(FanSubRejections.ReleaseFrozen, Rejection(await _bed.SaveAsync(
            new ReleaseCreditDraft(releaseId, published.Id.Version, ipId, "Late credit", "Translation",
                ReleaseCreditScope.IntellectualProperty))));

        PublishedReleasePageSet publishedSet;
        Guid publishedArchiveId;
        await using (var context = _bed.Read())
        {
            publishedSet = (await new FanSubReleasePageQueries(context).FindPublishedRelease(releaseId))
                .Match(
                    () => throw new InvalidOperationException("The published release was not visible."),
                    value => value);
            publishedArchiveId = await context.ReleaseArchiveRecords
                .Where(record => EF.Property<Guid>(record, VersionedColumns.Key) == releaseId
                                 && EF.Property<long>(record, VersionedColumns.Version) == published.Id.Version)
                .Select(record => record.FileId)
                .SingleAsync();
        }

        var draft = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(
                commands => commands.Update(
                    releaseId,
                    published.Id.Version,
                    new ReleaseDraft(unitId, "en-US", "Next draft"))));
        var draftPages = await _bed.ListReleasePagesAsync(releaseId, draft.Id.Version);
        Option<PublishedReleasePageSet> currentReaderSet;
        await using (var context = _bed.Read())
        {
            currentReaderSet = await new FanSubReleasePageQueries(context).FindPublishedRelease(releaseId);
        }

        var currentReader = currentReaderSet.Match(
            () => throw new InvalidOperationException("The previous published release was hidden by a draft."),
            value => value);
        var publishedPage = publishedSet.Pages[0];
        var currentPublishedPage = currentReader.Pages[0];
        var draftPage = draftPages.GetOrElse([])[0];

        Assert.Equal(published.Id.Version, currentReader.Release.Version);
        Assert.Equal(publishedPage.Id, currentPublishedPage.Id);
        Assert.NotEqual(publishedPage.Id, draftPage.Id);
        Assert.Equal(publishedPage.ImageId, draftPage.ImageId);
        Assert.Equal(["01.png", "02.png"], publishedSet.Pages.Select(page => page.FileName));
        Assert.Equal(["01.png", "02.png"], draftPages.GetOrElse([]).Select(page => page.FileName));
        Assert.Equal(["01.png", "02.png"], currentReader.Pages.Select(page => page.FileName));
        await using var verifyContext = _bed.Read();
        var verifyQueries = new FanSubCatalogQueries(verifyContext);
        Assert.True(await verifyContext.ReleaseTeamMemberships.AnyAsync(
            item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                    && EF.Property<long>(item, "ReleaseVersion") == draft.Id.Version
                    && EF.Property<Guid>(item, "TeamId") == teamId));
        Assert.True(await verifyContext.ReleaseChecklistItems.AnyAsync(
            item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                    && EF.Property<long>(item, "ReleaseVersion") == draft.Id.Version
                    && item.Text == "Proofread" && item.Completed));
        Assert.True(await verifyContext.ReleaseCredits.AnyAsync(
            item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                    && EF.Property<long>(item, "ReleaseVersion") == draft.Id.Version
                    && item.PersonName == "Translator" && item.Position == "Translation"));
        Assert.False((await new FanSubReleasePageQueries(verifyContext).FindPublishedPage(publishedPage.Id)).IsNone());
        Assert.True((await new FanSubReleasePageQueries(verifyContext)
            .FindPublishedPage(draftPage.Id)).IsNone());
        Assert.False((await new FanSubReleasePageQueries(verifyContext)
            .FindPublishedPage(publishedSet.Pages[1].Id)).IsNone());
        var publishedArchive = (await verifyQueries.FindPublishedReleaseArchive(publishedArchiveId))
            .Match(
                () => throw new InvalidOperationException("The published archive was hidden by a newer draft."),
                value => value);
        Assert.Equal(releaseId, publishedArchive.ReleaseId);
        Assert.Equal(published.Id.Version, publishedArchive.ReleaseVersion);
        Assert.Equal(unitId, publishedArchive.WorkUnitId);
        Assert.Equal(publishedArchive, (await verifyQueries.FindPublishedReleaseArchiveForRelease(releaseId)).ToNullable());
        Assert.True((await verifyQueries.FindPublishedReleaseArchiveForRelease(Guid.NewGuid())).IsNone());

        var downloadContext = new DefaultHttpContext();
        using var downloadServices = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        downloadContext.RequestServices = downloadServices;
        downloadContext.Response.Body = new MemoryStream();
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration());
        var download = await FanSubReleaseEndpoints.DownloadArchive(
            publishedArchiveId,
            downloadContext,
            verifyQueries,
            _bed.Files,
            configuration,
            CancellationToken.None);
        await download.ExecuteAsync(downloadContext);
        Assert.Equal(StatusCodes.Status200OK, downloadContext.Response.StatusCode);
        Assert.Equal("no-store", downloadContext.Response.Headers.CacheControl);
        Assert.Equal("application/zip", downloadContext.Response.ContentType);
        Assert.Contains(
            $"{unitId:N}-{releaseId:N}-v{published.Id.Version}.zip",
            downloadContext.Response.Headers.ContentDisposition.ToString());
        var currentDownloadContext = new DefaultHttpContext
        {
            RequestServices = downloadServices
        };
        currentDownloadContext.Response.Body = new MemoryStream();
        var currentDownload = await FanSubReleaseEndpoints.DownloadPublishedReleaseArchive(
            releaseId, currentDownloadContext, verifyQueries, _bed.Files, configuration, CancellationToken.None);
        await currentDownload.ExecuteAsync(currentDownloadContext);
        Assert.Equal(StatusCodes.Status200OK, currentDownloadContext.Response.StatusCode);
        Assert.Equal("no-store", currentDownloadContext.Response.Headers.CacheControl);
        Assert.Equal("application/zip", currentDownloadContext.Response.ContentType);
        Assert.Equal(((MemoryStream)downloadContext.Response.Body).ToArray(),
            ((MemoryStream)currentDownloadContext.Response.Body).ToArray());

        await using var hiddenContext = _bed.Read();
        hiddenContext.HiddenContentIds = [ipId];
        var restrictedQueries = new FanSubReleasePageQueries(hiddenContext);
        Assert.True((await restrictedQueries.FindPublishedRelease(releaseId)).IsNone());
        Assert.True((await restrictedQueries.FindPublishedPage(publishedPage.Id)).IsNone());
        Assert.True((await new FanSubCatalogQueries(hiddenContext)
            .FindPublishedReleaseArchive(publishedArchiveId)).IsNone());
        Assert.True((await new FanSubCatalogQueries(hiddenContext)
            .FindPublishedReleaseArchiveForRelease(releaseId)).IsNone());

        Assert.IsType<VersionedSaveResult.Saved>(await _bed.DeleteReleasePageAsync(
            releaseId, draft.Id.Version, draftPage.Id, draftPage.Version));
        var correction = Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId, draft.Id.Version, teamId, Guid.NewGuid(), "01.png", TestImages.Png(32, 32)));
        var remainingPage = draftPages.GetOrElse([])[1];
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.ReorderReleasePagesAsync(
            releaseId,
            draft.Id.Version,
            [new ReleasePageOrderItem(correction.Page.Id, correction.Page.Version),
                new ReleasePageOrderItem(remainingPage.Id, remainingPage.Version)]));
        await using (var unchangedContext = _bed.Read())
        {
            var unchanged = (await new FanSubReleasePageQueries(unchangedContext).FindPublishedRelease(releaseId))
                .Match(() => throw new InvalidOperationException("The published release disappeared."), value => value);
            Assert.Equal(publishedPage.ImageId, unchanged.Pages[0].ImageId);
            Assert.Equal(["01.png", "02.png"], unchanged.Pages.Select(page => page.FileName));
        }

        var nextSubmission = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Submit(releaseId, draft.Id.Version, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Review(
                    nextSubmission.Id.Key,
                    nextSubmission.Id.Version,
                    Guid.NewGuid(),
                    FanSubReleaseSubmissionStatus.Approved,
                    None)));
        var republished = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.PublishReleaseAsync(
                releaseId,
                draft.Id.Version,
                10 * 1024 * 1024,
                10 * 1024 * 1024));
        await using var republishedContext = _bed.Read();
        var republishedArchiveId = await republishedContext.ReleaseArchiveRecords
            .Where(record => EF.Property<Guid>(record, VersionedColumns.Key) == releaseId
                             && EF.Property<long>(record, VersionedColumns.Version) == republished.Id.Version)
            .Select(record => record.FileId)
            .SingleAsync();
        var republishedQueries = new FanSubCatalogQueries(republishedContext);
        var revisedPages = (await new FanSubReleasePageQueries(republishedContext).FindPublishedRelease(releaseId))
            .Match(() => throw new InvalidOperationException("The revised release was not visible."), value => value);
        Assert.Equal(["01.png", "02.png"], revisedPages.Pages.Select(page => page.FileName));
        Assert.Equal(correction.Page.ImageId, revisedPages.Pages[0].ImageId);
        Assert.Equal(publishedSet.Pages[1].ImageId, revisedPages.Pages[1].ImageId);
        Assert.True((await republishedQueries.FindPublishedReleaseArchive(publishedArchiveId)).IsNone());
        var currentArchive = (await republishedQueries.FindPublishedReleaseArchive(republishedArchiveId))
            .Match(
                () => throw new InvalidOperationException("The new published archive was not visible."),
                value => value);
        Assert.Equal(republished.Id.Version, currentArchive.ReleaseVersion);
        Assert.Equal(currentArchive, (await republishedQueries.FindPublishedReleaseArchiveForRelease(releaseId)).ToNullable());
    }

    [Fact]
    public async Task DeliveryUploadBoundsUnknownLengthBodiesAndSanitizesNames()
    {
        var releaseId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var http = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(http).Returns(Some(accountId));
        var commands = Substitute.For<IFanSubReleaseDeliveryCommands>();
        commands.AddFile(releaseId, 2, teamId, accountId, "subtitle.srt", Arg.Any<byte[]>(), 4, http.RequestAborted)
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(Guid.NewGuid(), 1)));
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration { MaxReleaseArchiveBytes = 4 });

        http.Request.Body = new MemoryStream(new byte[5]);
        var tooLarge = await FanSubReleaseDeliveryEndpoints.Upload(
            releaseId, teamId, 2, "subtitle.srt", http, identity, commands, configuration);
        Assert.Equal(413, Assert.IsAssignableFrom<IStatusCodeHttpResult>(tooLarge).StatusCode);
        await commands.DidNotReceiveWithAnyArgs().AddFile(default, default, default, default, default!, default!, default);

        http.Request.Body = new MemoryStream("text"u8.ToArray());
        var uploaded = await FanSubReleaseDeliveryEndpoints.Upload(
            releaseId, teamId, 2, "../subtitle.srt", http, identity, commands, configuration);
        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(uploaded).StatusCode);
        await commands.Received(1).AddFile(
            releaseId, 2, teamId, accountId, "subtitle.srt", Arg.Is<byte[]>(bytes => bytes.Length == 4), 4, http.RequestAborted);
    }

    [Fact]
    public async Task DeliveryDownloadsRequireAnExactVisibleItemAndEnforceSizeLimit()
    {
        var releaseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubReleaseDeliveryQueries>();
        var files = Substitute.For<IModuleFiles>();
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration { MaxReleaseArchiveBytes = 4 });
        var http = new DefaultHttpContext();
        queries.ListDraft(releaseId, 2, http.RequestAborted).Returns(Some<IReadOnlyList<ReleaseDeliveryListing>>(
            [new ReleaseDeliveryListing(itemId, 1, releaseId, 2, ReleaseDeliveryKind.File, "sub.srt", fileId, null)]));
        var missing = await FanSubReleaseDeliveryEndpoints.DownloadDraft(
            releaseId, Guid.NewGuid(), 2, http, queries, files, configuration);
        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(missing).StatusCode);
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 4, http.RequestAborted)
            .Returns(_ => Task.FromException<Option<IModuleFiles.FileContent>>(new ContentSizeLimitExceededException()));
        var tooLarge = await FanSubReleaseDeliveryEndpoints.DownloadDraft(
            releaseId, itemId, 2, http, queries, files, configuration);
        Assert.Equal(413, Assert.IsAssignableFrom<IStatusCodeHttpResult>(tooLarge).StatusCode);
    }

    [Fact]
    public async Task ArchiveByReleaseReturnsNotFoundWhenReleaseOrScopedFileIsUnavailable()
    {
        var releaseId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindPublishedReleaseArchiveForRelease(releaseId, Arg.Any<CancellationToken>()).Returns(None);
        var files = Substitute.For<IModuleFiles>();
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration());
        var context = new DefaultHttpContext();
        var missing = await FanSubReleaseEndpoints.DownloadPublishedReleaseArchive(
            releaseId, context, queries, files, configuration, CancellationToken.None);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<IStatusCodeHttpResult>(missing).StatusCode);
        queries.FindPublishedReleaseArchiveForRelease(releaseId, Arg.Any<CancellationToken>())
            .Returns(Some(new PublishedReleaseArchiveListing(releaseId, 1, Guid.NewGuid(), fileId)));
        files.GetScoped(FanSubFileTypes.ReleaseDownloads, releaseId, fileId, Arg.Any<CancellationToken>()).Returns(None);
        var missingFile = await FanSubReleaseEndpoints.DownloadPublishedReleaseArchive(
            releaseId, context, queries, files, configuration, CancellationToken.None);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<IStatusCodeHttpResult>(missingFile).StatusCode);
        await files.DidNotReceive().OpenScoped(
            Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ArchiveDownloadReturns413WhenScopedContentExceedsConfiguredLimit()
    {
        var fileId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindPublishedReleaseArchive(fileId, Arg.Any<CancellationToken>())
            .Returns(Some(new PublishedReleaseArchiveListing(releaseId, 2, Guid.NewGuid(), fileId)));
        queries.FindPublishedReleaseArchiveForRelease(releaseId, Arg.Any<CancellationToken>())
            .Returns(Some(new PublishedReleaseArchiveListing(releaseId, 2, Guid.NewGuid(), fileId)));
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(
                FanSubFileTypes.ReleaseDownloads,
                releaseId,
                fileId,
                Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(fileId, 1, "archive.zip", "application/zip", 64)));
        files.OpenScoped(
                FanSubFileTypes.ReleaseDownloads,
                releaseId,
                fileId,
                32,
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<Option<IModuleFiles.FileContent>>(
                new ContentSizeLimitExceededException()));
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration { MaxReleaseArchiveBytes = 32 });
        using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var httpContext = new DefaultHttpContext();
        httpContext.RequestServices = services;
        httpContext.Response.Body = new MemoryStream();

        var result = await FanSubReleaseEndpoints.DownloadArchive(
            fileId,
            httpContext,
            queries,
            files,
            configuration,
            CancellationToken.None);
        await result.ExecuteAsync(httpContext);

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, httpContext.Response.StatusCode);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl);
        httpContext.Response.Body.Position = 0;
        using var response = await JsonDocument.ParseAsync(httpContext.Response.Body);
        Assert.Equal(32, response.RootElement.GetProperty("maxBytes").GetInt64());
        var secondContext = new DefaultHttpContext { RequestServices = services };
        secondContext.Response.Body = new MemoryStream();
        var secondResult = await FanSubReleaseEndpoints.DownloadPublishedReleaseArchive(
            releaseId, secondContext, queries, files, configuration, CancellationToken.None);
        await secondResult.ExecuteAsync(secondContext);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, secondContext.Response.StatusCode);
        Assert.Equal("no-store", secondContext.Response.Headers.CacheControl);
        secondContext.Response.Body.Position = 0;
        Assert.True(JsonSchemas.IsValid("fansub-reader-archive-api-1.0.0",
            await JsonNode.ParseAsync(secondContext.Response.Body)));
    }

    [Fact]
    public async Task ReleaseQueriesReturnTheVisibleOwnerChainAndFilterByLocale()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(
            new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(
            new ReleaseDraft(unitId, "hu-HU", "Localized draft"));

        var found = await _bed.FindReleaseAsync(releaseId);
        var page = await _bed.ListReleasesAsync(unitId, "hu-HU");
        var wrongLocale = await _bed.ListReleasesAsync(unitId, "en-US");

        Assert.False(found.IsNone());
        var listing = found.Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal(ipId, listing.IntellectualPropertyId);
        Assert.Equal(workId, listing.WorkId);
        Assert.Equal(unitId, listing.WorkUnitId);
        Assert.Equal(1, page.Total);
        Assert.Equal(0, wrongLocale.Total);
    }

    [Fact]
    public async Task ChecklistAndTeamDeletionEndpointsReturnConflictAndNoContent()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", ""));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft("Team", "TEAM", ["Translator"], None, "A team", None));
        var checklist = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Translate", "en-US", false)));
        var membership = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        await using var context = _bed.Write();
        var http = new DefaultHttpContext();
        var checklistCommands = new ReleaseChecklistItemCommands(context);
        var membershipCommands = new ReleaseTeamMembershipCommands(context);

        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubReleaseEditorEndpoints.DeleteChecklistItem(
            releaseId, checklist.Id.Key, new(1, 2), http, checklistCommands, default));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubReleaseEditorEndpoints.DeleteTeamMembership(
            releaseId, membership.Id.Key, new(1, 2), http, membershipCommands, default));
        Assert.IsType<NoContent>(await FanSubReleaseEditorEndpoints.DeleteChecklistItem(
            releaseId, checklist.Id.Key, new(1, 1), http, checklistCommands, default));
        Assert.IsType<NoContent>(await FanSubReleaseEditorEndpoints.DeleteTeamMembership(
            releaseId, membership.Id.Key, new(1, 1), http, membershipCommands, default));
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task ChecklistAndCreditQueriesAreScopedToTheCurrentReleaseVersion()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", string.Empty));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Translate", "en-US", true)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Proofread", "en-US", false)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseCreditDraft(releaseId, 1, ipId, "Translator", "Translation", ReleaseCreditScope.IntellectualProperty)));

        var checklist = await _bed.ListReleaseChecklistItemsAsync(releaseId, 1);
        var progress = await _bed.GetReleaseChecklistProgressAsync(releaseId, 1);
        var credits = await _bed.ListReleaseCreditsAsync(releaseId, 1);
        var hiddenChecklist = await _bed.ListReleaseChecklistItemsAsync(releaseId, 1, releaseId);

        Assert.Equal(2, checklist.Total);
        Assert.Equal(
            new ReleaseChecklistProgress(2, 1, 50m),
            progress.Match(() => throw new InvalidOperationException(), value => value));
        Assert.Equal("Translation", Assert.Single(credits.Results.GetOrElse([])).Position);
        Assert.Empty(hiddenChecklist.Results.GetOrElse([]));
        Assert.True((await _bed.GetReleaseChecklistProgressAsync(Guid.NewGuid(), 1)).IsNone());
    }

    [Fact]
    public async Task ChecklistAndMembershipMutationsRequireExactCurrentReleaseAndItemVersions()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var otherUnitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 2", 2, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", string.Empty));
        var otherReleaseId = await _bed.CreateAsync(new ReleaseDraft(otherUnitId, "en-US", string.Empty));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Release Team",
            "RELEASE",
            ImmutableArray.Create("Translator"),
            None,
            "A release team",
            None));
        var removableTeamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Extra Team",
            "EXTRA",
            ImmutableArray.Create("Proofreader"),
            None,
            "An additional release team",
            None));
        var membership = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        var removableMembership = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, removableTeamId, 1)));
        var checklist = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Translate", "en-US", false)));
        var removableChecklist = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Proofread", "en-US", false)));

        foreach (var (id, parent, version) in new[]
                 {
                     (Guid.NewGuid(), releaseId, 1L), (checklist.Id.Key, otherReleaseId, 1L),
                     (checklist.Id.Key, releaseId, 2L)
                 })
        {
            Assert.IsType<VersionedSaveResult.NotFound>(
                await _bed.DeleteChecklistItemExactAsync(id, 1, parent, version));
        }
        foreach (var (id, parent, version) in new[]
                 {
                     (Guid.NewGuid(), releaseId, 1L), (membership.Id.Key, otherReleaseId, 1L),
                     (membership.Id.Key, releaseId, 2L)
                 })
        {
            Assert.IsType<VersionedSaveResult.NotFound>(
                await _bed.DeleteTeamMembershipExactAsync(id, 1, parent, version));
        }

        var moved = await _bed.WithCommandsAsync<ReleaseChecklistItemDraft, VersionedSaveResult>(
            commands => commands.Update(
                checklist.Id.Key,
                checklist.Id.Version,
                new ReleaseChecklistItemDraft(otherReleaseId, 1, "Moved item", "en-US", false)));
        Assert.Equal(FanSubRejections.ChecklistItemCannotMove, Rejection(moved));

        var staleDelete = await _bed.DeleteChecklistItemExactAsync(
                removableChecklist.Id.Key,
                removableChecklist.Id.Version + 1,
                releaseId,
                1);
        Assert.IsType<VersionedSaveResult.VersionConflict>(staleDelete);

        var deleted = await _bed.DeleteChecklistItemExactAsync(
            removableChecklist.Id.Key,
            removableChecklist.Id.Version,
            releaseId,
            1);
        Assert.IsType<VersionedSaveResult.Saved>(deleted);

        var staleMembershipDelete = await _bed.DeleteTeamMembershipExactAsync(
            removableMembership.Id.Key,
            removableMembership.Id.Version + 1,
            releaseId,
            1);
        Assert.IsType<VersionedSaveResult.VersionConflict>(staleMembershipDelete);
        var deletedMembership = await _bed.DeleteTeamMembershipExactAsync(
            removableMembership.Id.Key,
            removableMembership.Id.Version,
            releaseId,
            1);
        Assert.IsType<VersionedSaveResult.Saved>(deletedMembership);

        Assert.False(await _bed.IsReleaseSubmittedAsync(releaseId, 1));
        var submission = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Submit(releaseId, 1, teamId, Guid.NewGuid())));
        Assert.NotEqual(Guid.Empty, submission.Id.Key);
        Assert.True(await _bed.IsReleaseSubmittedAsync(releaseId, 1));
        Assert.False(await _bed.IsReleaseSubmittedAsync(releaseId, 2));
        Assert.False(await _bed.IsReleaseSubmittedAsync(otherReleaseId, 1));

        var frozenUpdate = await _bed.WithCommandsAsync<ReleaseChecklistItemDraft, VersionedSaveResult>(
            commands => commands.Update(
                checklist.Id.Key,
                checklist.Id.Version,
                new ReleaseChecklistItemDraft(releaseId, 1, "Updated", "en-US", true)));
        Assert.Equal(FanSubRejections.ReleaseVersionSubmitted, Rejection(frozenUpdate));

        var frozenMembershipDelete = await _bed.DeleteTeamMembershipExactAsync(
                membership.Id.Key,
                membership.Id.Version,
                releaseId,
                1);
        Assert.Equal(FanSubRejections.ReleaseVersionSubmitted, Rejection(frozenMembershipDelete));
        Assert.Equal(FanSubRejections.ReleaseVersionSubmitted, Rejection(
            await _bed.DeleteChecklistItemExactAsync(checklist.Id.Key, checklist.Id.Version, releaseId, 1)));

        var remaining = await _bed.ListReleaseChecklistItemsAsync(releaseId, 1);
        Assert.Equal(checklist.Id.Key, Assert.Single(remaining.Results.GetOrElse([])).Id);
    }

    [Fact]
    public async Task ReleaseChildrenValidateDraftAndParentVersions()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Chapter", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft("Test team", "TEST", ["Member"], None, "A team", None));
        var checklist = new ReleaseChecklistItemDraft(releaseId, 1, "Translate", "en", false);
        foreach (var invalid in new[]
                 {
                     checklist with { Text = " " },
                     checklist with { Text = new string('x', ReleaseChecklistItem.MaxTextLength + 1) },
                     checklist with { Locale = " " },
                     checklist with { Locale = new string('x', ReleaseChecklistItem.MaxLocaleLength + 1) }
                 })
        {
            Assert.Equal(FanSubRejections.InvalidChecklistItem, Rejection(await _bed.SaveAsync(invalid)));
        }
        Assert.Equal(FanSubRejections.UnknownRelease, Rejection(await _bed.SaveAsync(
            checklist with { ReleaseId = Guid.NewGuid() })));
        Assert.Equal(FanSubRejections.ReleaseFrozen, Rejection(await _bed.SaveAsync(
            checklist with { ReleaseVersion = 2 })));
        var membership = new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1);
        Assert.Equal(FanSubRejections.UnknownRelease, Rejection(await _bed.SaveAsync(
            membership with { ReleaseId = Guid.NewGuid() })));
        Assert.Equal(FanSubRejections.ReleaseFrozen, Rejection(await _bed.SaveAsync(
            membership with { ReleaseVersion = 2 })));
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(await _bed.SaveAsync(
            membership with { TeamId = Guid.NewGuid() })));
        Assert.Equal(FanSubRejections.UnknownReference, Rejection(await _bed.SaveAsync(
            membership with { TeamVersion = 2 })));

        var savedChecklist = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(checklist));
        var savedMembership = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(membership));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(
            commands => commands.Update(releaseId, 1, new ReleaseDraft(unitId, "en", "Updated"))));
        Assert.Equal(FanSubRejections.ReleaseFrozen, Rejection(await _bed.DeleteChecklistItemExactAsync(
            savedChecklist.Id.Key, savedChecklist.Id.Version, releaseId, 1)));
        Assert.Equal(FanSubRejections.ReleaseFrozen, Rejection(await _bed.DeleteTeamMembershipExactAsync(
            savedMembership.Id.Key, savedMembership.Id.Version, releaseId, 1)));
    }

    [Fact]
    public async Task ReleaseCreditsRequireValidFieldsAndMatchingOwnerScope()
    {
        var (propertyId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Chapter", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en", "Draft"));
        var draft = new ReleaseCreditDraft(releaseId, 1, propertyId, "Translator", "Translation",
            ReleaseCreditScope.IntellectualProperty);
        foreach (var invalid in new[]
                 {
                     draft with { PersonName = " " },
                     draft with { PersonName = new string('x', ReleaseCredit.MaxPersonNameLength + 1) },
                     draft with { Position = " " },
                     draft with { Position = new string('x', ReleaseCredit.MaxPositionLength + 1) },
                     draft with { AccountId = Guid.Empty },
                     draft with { Scope = (ReleaseCreditScope)999 }
                 })
        {
            Assert.Equal(FanSubRejections.InvalidCredit, Rejection(await _bed.SaveAsync(invalid)));
        }
        Assert.Equal(FanSubRejections.UnknownRelease, Rejection(await _bed.SaveAsync(
            draft with { ReleaseId = Guid.NewGuid() })));
        Assert.Equal(FanSubRejections.ReleaseFrozen, Rejection(await _bed.SaveAsync(
            draft with { ReleaseVersion = 2 })));
        foreach (var (scope, owner) in new[]
                 {
                     (ReleaseCreditScope.IntellectualProperty, propertyId),
                     (ReleaseCreditScope.Work, workId),
                     (ReleaseCreditScope.WorkUnit, unitId),
                     (ReleaseCreditScope.Release, releaseId)
                 })
        {
            Assert.Equal(FanSubRejections.UnknownReference, Rejection(await _bed.SaveAsync(
                draft with { Scope = scope, OwnerId = Guid.NewGuid() })));
            Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
                draft with { Scope = scope, OwnerId = owner }));
        }
    }

    [Fact]
    public async Task TranslationWorkUnitChoicesArePagedSearchedAndRequireActiveOwnerChain()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var firstUnit = await _bed.CreateAsync(new WorkUnitDraft("Episode One", 1, workId));
        var deletedUnit = await _bed.CreateAsync(new WorkUnitDraft("Special Chapter", 2, workId));
        var accentedUnit = await _bed.CreateAsync(new WorkUnitDraft("Átalakulás", 3, workId));
        var secondAccentedUnit = await _bed.CreateAsync(new WorkUnitDraft("Átalakulás 2", 4, workId));
        Assert.True(await _bed.WithCommandsAsync<WorkUnitDraft, bool>(commands => commands.Delete(deletedUnit)));
        var queries = await _bed.ListTranslationWorkUnitsAsync(Some("episode"));
        var hidden = await _bed.ListTranslationWorkUnitsAsync(Some("special"));

        Assert.Equal(1, queries.Total);
        Assert.Equal(firstUnit, Assert.Single(queries.Results.GetOrElse([])).Id);
        Assert.Equal(0, hidden.Total);
        foreach (var term in new[] { "Átalakulás", "átalakulás", "ÁTALAKULÁS" })
        {
            var accented = await _bed.ListTranslationWorkUnitsAsync(Some(term));
            Assert.Equal(2, accented.Total);
            Assert.Equal(new[] { accentedUnit, secondAccentedUnit },
                accented.Results.GetOrElse([]).Select(item => item.Id));
        }
        var secondPage = await _bed.ListTranslationWorkUnitsAsync(Some("átalakulás"), 2, 1);
        Assert.Equal(2, secondPage.Total);
        Assert.Equal(secondAccentedUnit, Assert.Single(secondPage.Results.GetOrElse([])).Id);
    }

    [Fact]
    public async Task TranslationWorkUnitSearchFiltersAndPagesInSql()
    {
        var (propertyId, workId) = await _bed.CreateOwnerChainAsync("Őrzők", "Évad");
        var first = await _bed.CreateAsync(new WorkUnitDraft("Árvíz 𐐀 %_\\[]().*+?{}^$|# ς", 1, workId));
        var second = await _bed.CreateAsync(new WorkUnitDraft("Árvíz 𐐀 %_\\[]().*+?{}^$|# second σ", 2, workId));
        await _bed.CreateAsync(new WorkUnitDraft("Árvíz unrelated", 3, workId));
        var statements = new List<string>();
        await using var context = _bed.Read(statements.Add);
        var queries = new FanSubCatalogQueries(context);
        var page = await queries.ListTranslationWorkUnits(
            new ListRequest(new Flipper(2, 1), Some("árvíz 𐐨 %_\\[]().*+?{}^$|#"), None));
        Assert.Equal(2, page.Total);
        Assert.Equal(second, Assert.Single(page.Results.GetOrElse([])).Id);
        Assert.Contains(statements, sql => sql.Contains("COUNT(", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("REGEXP", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(statements, sql => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("REGEXP", StringComparison.OrdinalIgnoreCase));

        foreach (var term in new[] { "σ", "ς", "Σ" })
        {
            var sigma = await queries.ListTranslationWorkUnits(
                new ListRequest(new Flipper(1, 10), Some(term), None));
            Assert.Equal(2, sigma.Total);
        }
        var literalDot = await queries.ListTranslationWorkUnits(
            new ListRequest(new Flipper(1, 10), Some("."), None));
        Assert.Equal(2, literalDot.Total);
        var dotless = await queries.ListTranslationWorkUnits(
            new ListRequest(new Flipper(1, 10), Some("ı"), None));
        Assert.Equal(0, dotless.Total);

        foreach (var name in new[] { "őRZŐK", "éVAD" })
        {
            var parent = await queries.ListTranslationWorkUnits(
                new ListRequest(new Flipper(1, 1), Some(name), None));
            Assert.Equal(3, parent.Total);
            Assert.Equal(first, Assert.Single(parent.Results.GetOrElse([])).Id);
        }

        await using var site = _bed.ReadSite();
        var siteResult = await new FanSubCatalogQueries(site).ListTranslationWorkUnits(
            new ListRequest(new Flipper(1, 1), Some("árvíz 𐐨"), None));
        Assert.Equal(2, siteResult.Total);
        Assert.Equal(first, Assert.Single(siteResult.Results.GetOrElse([])).Id);

        context.HiddenContentIds = [propertyId];
        var hidden = await queries.ListTranslationWorkUnits(
            new ListRequest(new Flipper(1, 10), Some("árvíz"), None));
        Assert.Equal(0, hidden.Total);
    }

    [Fact]
    public async Task TranslationWorkUnitSearchHandlesEmbeddedNullOnSqlite()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var id = await _bed.CreateAsync(new WorkUnitDraft("A\0B", 1, workId));
        var found = await _bed.ListTranslationWorkUnitsAsync(Some("a\0b"));
        Assert.Equal(id, Assert.Single(found.Results.GetOrElse([])).Id);
    }

    [Fact]
    public async Task CreditAccountLinksAreOptionalAndRejectEmptyIdentifiers()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", string.Empty));
        var accountId = Guid.NewGuid();

        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseCreditDraft(releaseId, 1, ipId, "Unlinked", "Translation",
                ReleaseCreditScope.IntellectualProperty)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseCreditDraft(releaseId, 1, ipId, "Linked", "Translation",
                ReleaseCreditScope.IntellectualProperty, accountId)));
        var invalid = await _bed.SaveAsync(
            new ReleaseCreditDraft(releaseId, 1, ipId, "Invalid", "Translation",
                ReleaseCreditScope.IntellectualProperty, Guid.Empty));

        Assert.Equal(FanSubRejections.InvalidCredit, Rejection(invalid));
        var credits = (await _bed.ListReleaseCreditsAsync(releaseId, 1)).Results.GetOrElse([]);
        Assert.Null(Assert.Single(credits, credit => credit.PersonName == "Unlinked").AccountId);
        Assert.Equal(accountId, Assert.Single(credits, credit => credit.PersonName == "Linked").AccountId);
    }

    [Fact]
    public async Task ProfileShowsOnlyApprovedTeamLinksForApprovedProfiles()
    {
        var accountId = Guid.NewGuid();
        var submission = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(
            await _bed.WithRegistrationCommandsAsync(commands => commands.Submit(
                new FanSubTeamDraft("Profile Team", "PROFILE", ImmutableArray.Create("Member"), None, "A team", None),
                accountId)));
        var requested = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithTeamAccountLinkCommandsAsync(commands =>
                commands.RequestLink(submission.Team.Key, submission.Team.Version, 0, accountId, accountId)));
        await using (var pending = _bed.Read())
        {
            Assert.Empty((await new FanSubProfileQueries(pending).Find(accountId)).Teams);
        }

        var link = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(commands =>
            commands.Review(requested.Id.Key, requested.Id.Version, Guid.NewGuid(),
                FanSubTeamMemberAccountLinkDecision.Approve, None)));
        await using (var unregistered = _bed.Read())
        {
            Assert.Empty((await new FanSubProfileQueries(unregistered).Find(accountId)).Teams);
        }
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(submission.Request.Key, submission.Request.Version, Guid.NewGuid(),
                FanSubTeamRegistrationStatus.Approved, None)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithTeamAccountLinkCommandsAsync(commands =>
            commands.RequestRemoval(link.Id.Key, link.Id.Version, accountId)));
        await using var approved = _bed.Read();
        var profile = await new FanSubProfileQueries(approved).Find(accountId);
        Assert.Equal("Profile Team", Assert.Single(profile.Teams).Name);
        Assert.Empty((await new FanSubProfileQueries(approved).Find(Guid.NewGuid())).Teams);
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(submission.Team.Key, submission.Team.Version,
                new FanSubTeamDraft("Profile Team", "PROFILE", ImmutableArray.Create("Other Member"),
                    None, "A team", None))));
        await using var updated = _bed.Read();
        Assert.Empty((await new FanSubProfileQueries(updated).Find(accountId)).Teams);
    }

    [Fact]
    public async Task ReleaseTeamMembershipsSupportCoWorkAndCarryProfileSnapshotsForward()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var firstTeamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "First Team",
            "FIRST",
            ImmutableArray.Create("Alice"),
            None,
            "First description",
            None));
        var secondTeamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Second Team",
            "SECOND",
            ImmutableArray.Create("Bob"),
            None,
            "Second description",
            None));
        var firstLogoId = await _bed.Files.Add(new IModuleFiles.Upload(
            FanSubFileTypes.TeamLogos,
            "first-team-logo.png",
            "image/png",
            [1, 2, 3]));
        var firstTeamWithLogo = await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(
                firstTeamId,
                1,
                new FanSubTeamDraft(
                    "First Team",
                    "FIRST",
                    ImmutableArray.Create("Alice"),
                    None,
                    "First description",
                    Some(firstLogoId))));
        Assert.IsType<VersionedSaveResult.Saved>(firstTeamWithLogo);
        var otherTeamLogoScope = await _bed.Files.GetScoped(
            FanSubFileTypes.TeamLogos,
            secondTeamId,
            firstLogoId);
        Assert.True(otherTeamLogoScope.IsNone());

        var firstMembership = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, firstTeamId, 2)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, secondTeamId, 1)));
        var duplicate = await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, firstTeamId, 2));
        var moved = await _bed.WithCommandsAsync<ReleaseTeamMembershipDraft, VersionedSaveResult>(
            commands => commands.Update(
                firstMembership.Id.Key,
                firstMembership.Id.Version,
                new ReleaseTeamMembershipDraft(releaseId, 1, secondTeamId, 1)));
        var initialTeams = await _bed.ListReleaseTeamMembershipsAsync(releaseId, 1);
        var hiddenTeams = await _bed.ListReleaseTeamMembershipsAsync(releaseId, 1, releaseId);
        var deleted = await _bed.WithCommandsAsync<ReleaseTeamMembershipDraft, bool>(
            commands => commands.Delete(firstMembership.Id.Key));
        var restored = await _bed.WithCommandsAsync<ReleaseTeamMembershipDraft, bool>(
            commands => commands.Restore(firstMembership.Id.Key));

        Assert.Equal(FanSubRejections.DuplicateTeamMembership, Rejection(duplicate));
        Assert.Equal(FanSubRejections.InvalidTeamMembership, Rejection(moved));
        Assert.Equal(2, initialTeams.Total);
        Assert.Empty(hiddenTeams.Results.GetOrElse([]));
        Assert.True(deleted);
        Assert.True(restored);

        var secondLogoId = await _bed.Files.Add(new IModuleFiles.Upload(
            FanSubFileTypes.TeamLogos,
            "updated-first-team-logo.png",
            "image/png",
            [4, 5, 6]));
        var teamUpdated = await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(
                firstTeamId,
                2,
                new FanSubTeamDraft(
                    "First Team Updated",
                    "FIRST",
                    ImmutableArray.Create("Alice"),
                    None,
                    "Updated description",
                    Some(secondLogoId))));
        Assert.IsType<VersionedSaveResult.Saved>(teamUpdated);
        var releaseUpdated = await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(
            commands => commands.Update(releaseId, 1, new ReleaseDraft(unitId, "en-US", "Updated draft")));
        Assert.IsType<VersionedSaveResult.Saved>(releaseUpdated);

        var nextVersionTeams = await _bed.ListReleaseTeamMembershipsAsync(releaseId, 2);
        var snapshottedFirstTeam = nextVersionTeams.Results.GetOrElse([])
            .Single(team => team.TeamId == firstTeamId);
        var oldMembershipDelete = await _bed.WithCommandsAsync<ReleaseTeamMembershipDraft, bool>(
            commands => commands.Delete(firstMembership.Id.Key));
        var auditLabels = await _bed.GetAuditLabelsAsync(firstTeamId, snapshottedFirstTeam.Id);

        Assert.Equal(2, nextVersionTeams.Total);
        Assert.Equal(2, snapshottedFirstTeam.TeamVersion);
        Assert.Equal("First Team", snapshottedFirstTeam.TeamFullName);
        Assert.Equal(Some(firstLogoId), snapshottedFirstTeam.TeamLogoId);
        Assert.NotEqual(Some(secondLogoId), snapshottedFirstTeam.TeamLogoId);
        Assert.False(oldMembershipDelete);
        Assert.Contains(new AuditLabel(firstTeamId, "First Team Updated"), auditLabels);
        Assert.Contains(new AuditLabel(snapshottedFirstTeam.Id, "FIRST release membership"), auditLabels);
    }

    [Fact]
    public async Task ReleaseChildrenCannotBeDeletedOrRestoredAfterTheirDraftVersionIsSuperseded()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", string.Empty));
        var checklistId = await _bed.CreateAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Translate", "en-US", false));
        var creditId = await _bed.CreateAsync(
            new ReleaseCreditDraft(releaseId, 1, ipId, "Translator", "Translation", ReleaseCreditScope.IntellectualProperty));
        var checklistDeleted = await _bed.WithCommandsAsync<ReleaseChecklistItemDraft, bool>(
            commands => commands.Delete(checklistId));
        Assert.True(checklistDeleted);

        var updated = await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(
            commands => commands.Update(releaseId, 1, new ReleaseDraft(unitId, "en-US", "Updated")));
        Assert.IsType<VersionedSaveResult.Saved>(updated);

        var checklistRestored = await _bed.WithCommandsAsync<ReleaseChecklistItemDraft, bool>(
            commands => commands.Restore(checklistId));
        var creditDeleted = await _bed.WithCommandsAsync<ReleaseCreditDraft, bool>(
            commands => commands.Delete(creditId));

        Assert.False(checklistRestored);
        Assert.False(creditDeleted);
    }

    [Fact]
    public async Task ReleaseSubmissionNotificationsRespectReviewAndOwnerVisibility()
    {
        var (propertyId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft("Test team", "TEST",
            ["Member"], None, "A team", None));
        await _bed.CreateAsync(new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1));
        var user = Guid.NewGuid();
        var submitted = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 1, teamId, user)));
        await using var context = _bed.Read();
        var store = new NotificationStore(context);
        var access = new FanSubNotificationAccess(context);
        var pending = Assert.Single(await store.Candidates(user),
            item => item.TitleKey == "fansub.notifications.releasePending");
        var pendingNotice = new ModuleNotification(pending.ModuleKey, pending.EventKey, pending.TitleKey,
            pending.Link, None, Some(FanSubModuleNames.ReleaseSubmissionModerationGrant));
        Assert.True(await access.CanReadForUser(user, pendingNotice, default));
        Assert.False(await access.CanReadForUser(user, pendingNotice with { RequiredGrant = None }, default));
        Assert.False(await access.CanReadForUser(user, pendingNotice with { RecipientId = Some(user) }, default));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(submitted.Id.Key, submitted.Id.Version, Guid.NewGuid(),
                FanSubReleaseSubmissionStatus.ChangesRequested, None)));
        Assert.False(await access.CanReadForUser(user, pendingNotice, default));
        var reviewed = Assert.Single(await store.Candidates(user),
            item => item.TitleKey == "fansub.notifications.releaseChangesRequested");
        var reviewedNotice = new ModuleNotification(reviewed.ModuleKey, reviewed.EventKey, reviewed.TitleKey,
            reviewed.Link, Some(user), Some(FanSubModuleNames.TranslationWriteGrant));
        Assert.Equal($"#/manage/fansub/releases/unit/{unitId}", reviewed.Link);
        Assert.True(await access.CanReadForUser(user, reviewedNotice, default));
        Assert.False(await access.CanReadForUser(Guid.NewGuid(), reviewedNotice, default));
        Assert.False(await access.CanReadForUser(user, reviewedNotice with { RequiredGrant = None }, default));
        var other = Guid.NewGuid();
        Assert.False(await access.CanReadForUser(other, reviewedNotice with { RecipientId = Some(other) }, default));
        context.HiddenContentIds = [propertyId];
        Assert.False(await access.CanReadForUser(user, reviewedNotice, default));
    }

    [Fact]
    public async Task ReleaseSubmissionsSnapshotTeamsAndRequireFreshModerationForLaterVersions()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Translation draft"));
        var registration = await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Submit(
                new FanSubTeamDraft(
                    "Pending Team",
                    "PENDING",
                    ImmutableArray.Create("Translator"),
                    Some("https://example.org/pending"),
                    "A pending team",
                    None),
                Guid.NewGuid()));
        var registeredTeam = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(registration);
        var adminManagedTeamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Admin Managed Team",
            "ADMIN",
            ImmutableArray.Create("Editor"),
            Some("https://example.org/admin"),
            "A managed team without a registration request",
            None));
        var firstMembership = Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, registeredTeam.Team.Key, registeredTeam.Team.Version)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, adminManagedTeamId, 1)));

        Assert.Equal(FanSubRejections.UnknownRelease, Rejection(await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(Guid.NewGuid(), 1, adminManagedTeamId, Guid.NewGuid()))));
        Assert.Equal(FanSubRejections.InvalidReleaseSubmission, Rejection(await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 0, adminManagedTeamId, Guid.NewGuid()))));
        Assert.Equal(FanSubRejections.UnknownSubmitterTeam, Rejection(await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 1, Guid.NewGuid(), Guid.NewGuid()))));
        var pendingTeamSubmission = await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 1, registeredTeam.Team.Key, Guid.NewGuid()));
        Assert.Equal(FanSubRejections.TeamNotEligibleForSubmission, Rejection(pendingTeamSubmission));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(
                registeredTeam.Request.Key,
                registeredTeam.Request.Version,
                Guid.NewGuid(),
                FanSubTeamRegistrationStatus.Approved,
                None)));
        var submission = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 1, registeredTeam.Team.Key, Guid.NewGuid())));
        foreach (var (reviewer, decision, note) in new[]
                 {
                     (Guid.Empty, FanSubReleaseSubmissionStatus.Approved, (Option<string>)None),
                     (Guid.NewGuid(), FanSubReleaseSubmissionStatus.Pending, (Option<string>)None),
                     (Guid.NewGuid(), FanSubReleaseSubmissionStatus.Approved,
                         Some(new string('x', FanSubReleaseSubmission.MaxDecisionNoteLength + 1)))
                 })
        {
            Assert.Equal(FanSubRejections.InvalidReleaseSubmissionDecision, Rejection(
                await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                    commands.Review(submission.Id.Key, submission.Id.Version, reviewer, decision, note))));
        }
        var pendingList = await _bed.ListReleaseSubmissionsAsync(Some(FanSubReleaseSubmissionStatus.Pending));
        var duplicate = await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 1, adminManagedTeamId, Guid.NewGuid()));
        var participants = await _bed.ListReleaseTeamMembershipsAsync(releaseId, 1);
        var membershipDelete = await _bed.WithCommandsAsync<ReleaseTeamMembershipDraft, bool>(
            commands => commands.Delete(firstMembership.Id.Key));
        var checklistAfterSubmission = await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Translate", "en-US", false));
        var creditAfterSubmission = await _bed.SaveAsync(
            new ReleaseCreditDraft(
                releaseId,
                1,
                ipId,
                "Translator",
                "Translation",
                ReleaseCreditScope.IntellectualProperty));
        var changesRequested = await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(
                submission.Id.Key,
                submission.Id.Version,
                Guid.NewGuid(),
                FanSubReleaseSubmissionStatus.ChangesRequested,
                Some("Please revise the translation.")));
        var changesRequestedListing = await _bed.FindReleaseSubmissionAsync(submission.Id.Key);

        Assert.Equal(FanSubRejections.DuplicateReleaseSubmission, Rejection(duplicate));
        Assert.Equal(submission.Id.Key, Assert.Single(pendingList.Results.GetOrElse([])).Id);
        Assert.Equal(2, participants.Total);
        Assert.False(membershipDelete);
        Assert.Equal(FanSubRejections.ReleaseVersionSubmitted, Rejection(checklistAfterSubmission));
        Assert.Equal(FanSubRejections.ReleaseVersionSubmitted, Rejection(creditAfterSubmission));
        Assert.IsType<VersionedSaveResult.Saved>(changesRequested);
        Assert.Equal(
            Some("Please revise the translation."),
            changesRequestedListing.Match(
                () => throw new InvalidOperationException(),
                value => value.DecisionNote));

        var changedRelease = await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(
            commands => commands.Update(releaseId, 1, new ReleaseDraft(unitId, "en-US", "Revised translation")));
        Assert.IsType<VersionedSaveResult.Saved>(changedRelease);
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(
                registeredTeam.Team.Key,
                registeredTeam.Team.Version,
                new FanSubTeamDraft(
                    "Pending Team Updated",
                    "PENDING",
                    ImmutableArray.Create("Translator", "Editor"),
                    Some("https://example.org/pending"),
                    "Updated profile",
                    None))));
        var resubmission = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 2, registeredTeam.Team.Key, Guid.NewGuid())));
        var approved = await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(
                resubmission.Id.Key,
                resubmission.Id.Version,
                Guid.NewGuid(),
                FanSubReleaseSubmissionStatus.Approved,
                None));
        var listing = await _bed.FindReleaseSubmissionAsync(resubmission.Id.Key);
        var release = await _bed.FindReleaseAsync(releaseId);
        var previousSubmission = await _bed.FindReleaseSubmissionAsync(submission.Id.Key);

        Assert.IsType<VersionedSaveResult.Saved>(approved);
        Assert.Equal(
            FanSubReleaseSubmissionStatus.Approved,
            listing.Match(() => throw new InvalidOperationException(), value => value.Status));
        Assert.False(listing.Match(() => true, value => value.ReviewedBy.IsNone()));
        Assert.False(listing.Match(() => true, value => value.ReviewedAt.IsNone()));
        Assert.Equal(
            FanSubReleaseSubmissionStatus.ChangesRequested,
            previousSubmission.Match(() => throw new InvalidOperationException(), value => value.Status));
        Assert.False(previousSubmission.Match(() => false, value => value.IsCurrentDraft));
        Assert.Equal(ReleaseStatus.Draft, release.Match(() => throw new InvalidOperationException(), value => value.Status));
        Assert.Equal(registeredTeam.Team.Key, listing.Match(() => Guid.Empty, value => value.SubmitterTeamId));
        Assert.Equal(registeredTeam.Team.Version, listing.Match(() => 0, value => value.SubmitterTeamVersion));
        Assert.Equal(
            "Pending Team",
            listing.Match(() => string.Empty, value => value.SubmitterTeamFullName));
        Assert.Contains(
            new AuditLabel(submission.Id.Key, "en-US release submission"),
            await _bed.GetAuditLabelsAsync(submission.Id.Key));
    }

    [Fact]
    public async Task StaleReleaseSubmissionsCannotBeApprovedAndRejectedRegistrationCannotSubmit()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Admin Managed Team",
            "ADMIN",
            ImmutableArray.Create("Translator"),
            Some("https://example.org/admin"),
            "Managed by the catalog",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        var submission = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 1, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(
            commands => commands.Update(releaseId, 1, new ReleaseDraft(unitId, "en-US", "New draft"))));
        var staleReview = await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(
                submission.Id.Key,
                submission.Id.Version,
                Guid.NewGuid(),
                FanSubReleaseSubmissionStatus.Approved,
                None));
        var currentSubmission = Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(
            commands => commands.Submit(releaseId, 2, teamId, Guid.NewGuid())));
        var rejectedDecision = await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(
                currentSubmission.Id.Key,
                currentSubmission.Id.Version,
                Guid.NewGuid(),
                FanSubReleaseSubmissionStatus.Rejected,
                Some("The release needs substantial revisions.")));
        var rejectedListing = await _bed.FindReleaseSubmissionAsync(currentSubmission.Id.Key);

        Assert.IsType<VersionedSaveResult.Rejected>(await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(
                currentSubmission.Id.Key,
                rejectedListing.Match(() => 0, value => value.Version),
                Guid.NewGuid(),
                (FanSubReleaseSubmissionStatus)999,
                None)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(
                currentSubmission.Id.Key,
                999,
                Guid.NewGuid(),
                FanSubReleaseSubmissionStatus.Approved,
                None)));
        Assert.IsType<VersionedSaveResult.NotFound>(await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(
                Guid.NewGuid(),
                1,
                Guid.NewGuid(),
                FanSubReleaseSubmissionStatus.Approved,
                None)));

        var rejectedRegistration = await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Submit(
                new FanSubTeamDraft(
                    "Rejected Team",
                    "REJECTED",
                    ImmutableArray.Create("Translator"),
                    Some("https://example.org/rejected"),
                    "Pending registration",
                    None),
                Guid.NewGuid()));
        var registrationRequest = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(rejectedRegistration);
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Review(
                registrationRequest.Request.Key,
                registrationRequest.Request.Version,
                Guid.NewGuid(),
                FanSubTeamRegistrationStatus.Rejected,
                "Registration rejected")));
        var secondUnitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 2", 2, workId));
        var secondReleaseId = await _bed.CreateAsync(new ReleaseDraft(secondUnitId, "en-US", "Draft"));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(secondReleaseId, 1, registrationRequest.Team.Key, registrationRequest.Team.Version)));
        var blockedSubmission = await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Submit(secondReleaseId, 1, registrationRequest.Team.Key, Guid.NewGuid()));
        var pendingTeamRegistration = await _bed.WithRegistrationCommandsAsync(commands =>
            commands.Submit(
                new FanSubTeamDraft(
                    "Profile Versioned Team",
                    "VERSIONED",
                    ImmutableArray.Create("Translator"),
                    Some("https://example.org/versioned"),
                    "Pending version-one profile",
                    None),
                Guid.NewGuid()));
        var versionedTeam = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(pendingTeamRegistration);
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithCommandsAsync<FanSubTeamDraft, VersionedSaveResult>(
            commands => commands.Update(
                versionedTeam.Team.Key,
                versionedTeam.Team.Version,
                new FanSubTeamDraft(
                    "Profile Versioned Team Updated",
                    "VERSIONED",
                    ImmutableArray.Create("Translator"),
                    Some("https://example.org/versioned"),
                    "Unreviewed version-two profile",
                    None))));
        var thirdUnitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 3", 3, workId));
        var thirdReleaseId = await _bed.CreateAsync(new ReleaseDraft(thirdUnitId, "en-US", "Draft"));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(thirdReleaseId, 1, versionedTeam.Team.Key, 2)));
        var unreviewedProfileSubmission = await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Submit(thirdReleaseId, 1, versionedTeam.Team.Key, Guid.NewGuid()));

        Assert.Equal(FanSubRejections.ReleaseSubmissionStale, Rejection(staleReview));
        Assert.IsType<VersionedSaveResult.Saved>(rejectedDecision);
        Assert.Equal(
            FanSubReleaseSubmissionStatus.Rejected,
            rejectedListing.Match(() => throw new InvalidOperationException(), value => value.Status));
        Assert.Equal(FanSubRejections.TeamNotEligibleForSubmission, Rejection(blockedSubmission));
        Assert.Equal(FanSubRejections.TeamNotEligibleForSubmission, Rejection(unreviewedProfileSubmission));
    }

    [Fact]
    public async Task WorkSubscriptionEndpointsRequireIdentityAndRespectVisibility()
    {
        var (_, workId) = await _bed.CreateOwnerChainAsync();
        await using var context = _bed.Write();
        var subscriptions = new FanSubWorkSubscriptions(context);
        var identity = Substitute.For<IModuleIdentity>();
        var http = new DefaultHttpContext();
        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubWorkSubscriptionEndpoints.Get(
            workId, http, identity, context, subscriptions));
        Assert.IsType<UnauthorizedHttpResult>(await FanSubWorkSubscriptionEndpoints.Add(
            workId, http, identity, subscriptions));
        Assert.IsType<UnauthorizedHttpResult>(await FanSubWorkSubscriptionEndpoints.Remove(
            workId, http, identity, subscriptions));

        identity.UserId(http).Returns(Some(Guid.NewGuid()));
        var missing = Guid.NewGuid();
        Assert.IsType<NotFound>(await FanSubWorkSubscriptionEndpoints.Get(
            missing, http, identity, context, subscriptions));
        Assert.IsType<NotFound>(await FanSubWorkSubscriptionEndpoints.Add(
            missing, http, identity, subscriptions));
        Assert.IsType<NoContent>(await FanSubWorkSubscriptionEndpoints.Remove(
            missing, http, identity, subscriptions));
        Assert.IsType<NoContent>(await FanSubWorkSubscriptionEndpoints.Add(
            workId, http, identity, subscriptions));
        var subscribed = Assert.IsType<JsonHttpResult<FanSubWorkSubscriptionResponse>>(
            await FanSubWorkSubscriptionEndpoints.Get(workId, http, identity, context, subscriptions));
        Assert.True(subscribed.Value!.IsSubscribed);
        Assert.IsType<NoContent>(await FanSubWorkSubscriptionEndpoints.Remove(
            workId, http, identity, subscriptions));
        var unsubscribed = Assert.IsType<JsonHttpResult<FanSubWorkSubscriptionResponse>>(
            await FanSubWorkSubscriptionEndpoints.Get(workId, http, identity, context, subscriptions));
        Assert.False(unsubscribed.Value!.IsSubscribed);
        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
    }

    [Theory]
    [InlineData(WorkKind.Manga, FanSubRejections.InvalidReleaseArchive)]
    [InlineData(WorkKind.AnimeSeries, FanSubRejections.ReleaseDeliveryRequired)]
    public async Task PublishingRejectsEmptyPageAndDeliveryState(WorkKind kind, string expected)
    {
        var ipId = await _bed.CreateAsync(new IntellectualPropertyDraft(
            $"{kind} property", "", None, None));
        var workId = await _bed.CreateAsync(new WorkDraft($"{kind} work", "", kind, ipId));
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Unit", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            $"{kind} team",
            $"EMPTY{(int)kind}",
            ["Member"],
            None,
            "Team",
            None));
        await _bed.SaveAsync(new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1));
        var submitted = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Submit(releaseId, 1, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Review(
                    submitted.Id.Key,
                    submitted.Id.Version,
                    Guid.NewGuid(),
                    FanSubReleaseSubmissionStatus.Approved,
                    None)));

        Assert.Equal(expected, Rejection(
            await _bed.PublishReleaseAsync(releaseId, 1, 1024 * 1024, 1024 * 1024)));
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(1, long.MaxValue, 1, 1)]
    [InlineData(1, 1, 0, 1)]
    [InlineData(1, 1, 1, 0)]
    public async Task PublishingRejectsInvalidLimitsBeforeLoadingRelease(
        int hasRelease, long version, int maximumPageBytes, long maximumArchiveBytes)
    {
        var result = await _bed.PublishReleaseAsync(
            hasRelease == 0 ? Guid.Empty : Guid.NewGuid(), version, maximumPageBytes, maximumArchiveBytes);
        Assert.Equal(FanSubRejections.InvalidReleaseArchive, Rejection(result));
    }

    [Theory]
    [InlineData("", ReleaseDeliveryKind.WebLink, false, "https://example.org")]
    [InlineData("bad\nname", ReleaseDeliveryKind.WebLink, false, "https://example.org")]
    [InlineData("link", ReleaseDeliveryKind.WebLink, false, "javascript:alert(1)")]
    [InlineData("link", ReleaseDeliveryKind.MagnetLink, false, "https://example.org")]
    [InlineData("file", ReleaseDeliveryKind.File, false, null)]
    [InlineData("file", ReleaseDeliveryKind.File, true, "https://example.org")]
    public async Task PublishingRejectsCorruptDeliveryEntries(
        string name, ReleaseDeliveryKind kind, bool hasFile, string? address)
    {
        var propertyId = await _bed.CreateAsync(new IntellectualPropertyDraft("Delivery property", "", None, None));
        var workId = await _bed.CreateAsync(new WorkDraft("Video", "", WorkKind.AnimeSeries, propertyId));
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft("Delivery Team", "DELIVERY", ["Member"], None, "Team", None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        var submission = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands => commands.Submit(releaseId, 1, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(submission.Id.Key, submission.Id.Version, Guid.NewGuid(), FanSubReleaseSubmissionStatus.Approved, None)));
        await using (var context = _bed.Write())
        {
            var item = new ReleaseDeliveryItem(kind, name, hasFile ? Guid.NewGuid() : null, address);
            context.Set<ReleaseDeliveryItem>().Add(item);
            context.Entry(item).StampVersionedKey(Guid.NewGuid(), 1);
            context.Entry(item).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            context.Entry(item).Property<long>("ReleaseVersion").CurrentValue = 1;
            await context.SaveChangesAsync();
        }

        Assert.Equal(FanSubRejections.InvalidReleaseDelivery,
            Rejection(await _bed.PublishReleaseAsync(releaseId, 1, 1024, 1024)));
    }

    [Fact]
    public async Task PublishingFileDeliveryRequiresScopedNonemptyContentWithinLimit()
    {
        var propertyId = await _bed.CreateAsync(new IntellectualPropertyDraft("File property", "", None, None));
        var workId = await _bed.CreateAsync(new WorkDraft("Video", "", WorkKind.AnimeSeries, propertyId));
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Draft"));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft("File Team", "FILES", ["Member"], None, "Team", None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        var submission = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands => commands.Submit(releaseId, 1, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(submission.Id.Key, submission.Id.Version, Guid.NewGuid(), FanSubReleaseSubmissionStatus.Approved, None)));
        var fileId = Guid.NewGuid();
        await using (var context = _bed.Write())
        {
            var item = new ReleaseDeliveryItem(ReleaseDeliveryKind.File, "file", fileId, null);
            context.Set<ReleaseDeliveryItem>().Add(item);
            context.Entry(item).StampVersionedKey(Guid.NewGuid(), 1);
            context.Entry(item).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            context.Entry(item).Property<long>("ReleaseVersion").CurrentValue = 1;
            await context.SaveChangesAsync();
        }
        var files = Substitute.For<IModuleFiles>();
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 1024, Arg.Any<CancellationToken>())
            .Returns((Option<IModuleFiles.FileContent>)None);
        Assert.Equal(FanSubRejections.InvalidReleaseDelivery,
            Rejection(await _bed.PublishReleaseWithFilesAsync(releaseId, 1, 1024, 1024, files)));
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 1024, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<Option<IModuleFiles.FileContent>>(new ContentSizeLimitExceededException()));
        Assert.Equal(FanSubRejections.ReleaseDeliveryTooLarge,
            Rejection(await _bed.PublishReleaseWithFilesAsync(releaseId, 1, 1024, 1024, files)));
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 1024, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("application/octet-stream", [])));
        Assert.Equal(FanSubRejections.InvalidReleaseDelivery,
            Rejection(await _bed.PublishReleaseWithFilesAsync(releaseId, 1, 1024, 1024, files)));
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 1024, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("application/octet-stream", [1])));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.PublishReleaseWithFilesAsync(releaseId, 1, 1024, 1024, files));
    }

    [Fact]
    public async Task PublishingRequiresExactApprovalAndStoresTheCompleteVersionedArchive()
    {
        var (ipId, workId) = await _bed.CreateOwnerChainAsync();
        Assert.IsType<VersionedSaveResult.NotFound>(
            await _bed.PublishReleaseAsync(Guid.NewGuid(), 1, 10 * 1024 * 1024, 1024 * 1024));
        var subscriber = Guid.NewGuid();
        var unsubscribed = Guid.NewGuid();
        await using (var subscriptionContext = _bed.Write())
        {
            var subscriptions = new FanSubWorkSubscriptions(subscriptionContext);
            Assert.True(await subscriptions.Set(subscriber, workId, true));
            Assert.True(await subscriptions.Set(subscriber, workId, true));
            Assert.True(await subscriptions.IsSubscribed(subscriber, workId));
            Assert.True(await subscriptions.Set(unsubscribed, workId, true));
            Assert.True(await subscriptions.Set(unsubscribed, workId, false));
            Assert.False(await subscriptions.IsSubscribed(unsubscribed, workId));
        }
        var creditedAccountId = Guid.NewGuid();
        var ipOnlyAccountId = Guid.NewGuid();
        var unitId = await _bed.CreateAsync(new WorkUnitDraft("Episode 1", 1, workId));
        var releaseId = await _bed.CreateAsync(new ReleaseDraft(unitId, "en-US", "Translation"));
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await _bed.PublishReleaseAsync(releaseId, 2, 10 * 1024 * 1024, 1024 * 1024));
        var teamId = await _bed.CreateAsync(new FanSubTeamDraft(
            "Publishing Team",
            "PUBLISH",
            ImmutableArray.Create("Translator"),
            None,
            "A release team",
            None));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseTeamMembershipDraft(releaseId, 1, teamId, 1)));
        var firstPage = Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            Guid.NewGuid(),
            "01.png",
            TestImages.Png(16, 16)));
        Assert.IsType<ReleasePageUploadResult.Saved>(await _bed.UploadPageAsync(
            releaseId,
            1,
            teamId,
            Guid.NewGuid(),
            "02.png",
            TestImages.Png(16, 16)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseChecklistItemDraft(releaseId, 1, "Translate", "en-US", true)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseCreditDraft(
                releaseId,
                1,
                releaseId,
                "Translator",
                "Translation",
                ReleaseCreditScope.Release,
                creditedAccountId)));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.SaveAsync(
            new ReleaseCreditDraft(releaseId, 1, ipId, "IP contributor", "Consultant",
                ReleaseCreditScope.IntellectualProperty, ipOnlyAccountId)));
        await using (var draftContext = _bed.Read())
        {
            Assert.Empty((await new FanSubProfileQueries(draftContext).Find(creditedAccountId)).Properties);
            Assert.True(await new FanSubFavourites(draftContext)
                .IsVisible(FanSubFavouriteKinds.IntellectualProperty, ipId));
        }

        var unapproved = await _bed.PublishReleaseAsync(releaseId, 1, 10 * 1024 * 1024, 1024 * 1024);
        Assert.Equal(FanSubRejections.ReleaseSubmissionNotApproved, Rejection(unapproved));

        var submitted = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Submit(releaseId, 1, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Review(
                    submitted.Id.Key,
                    submitted.Id.Version,
                    Guid.NewGuid(),
                    FanSubReleaseSubmissionStatus.Approved,
                    None)));

        var edited = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(
                commands => commands.Update(releaseId, 1, new ReleaseDraft(unitId, "en-US", "Revised translation"))));
        Assert.Equal(
            FanSubRejections.ReleaseSubmissionNotApproved,
            Rejection(await _bed.PublishReleaseAsync(releaseId, edited.Id.Version, 10 * 1024 * 1024, 1024 * 1024)));
        var resubmitted = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Submit(releaseId, edited.Id.Version, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Review(
                    resubmitted.Id.Key,
                    resubmitted.Id.Version,
                    Guid.NewGuid(),
                    FanSubReleaseSubmissionStatus.Approved,
                    None)));

        var unreadableFiles = Substitute.For<IModuleFiles>();
        unreadableFiles.OpenScoped(
                FanSubFileTypes.ReleasePages, releaseId, Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns((Option<IModuleFiles.FileContent>)None);
        Assert.Equal(FanSubRejections.UnknownReleasePageImage,
            Rejection(await _bed.PublishReleaseWithFilesAsync(releaseId, edited.Id.Version, 1024, 1024 * 1024, unreadableFiles)));
        unreadableFiles.OpenScoped(
                FanSubFileTypes.ReleasePages, releaseId, Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<Option<IModuleFiles.FileContent>>(new ContentSizeLimitExceededException()));
        Assert.Equal(FanSubRejections.ReleasePageTooLarge,
            Rejection(await _bed.PublishReleaseWithFilesAsync(releaseId, edited.Id.Version, 1024, 1024 * 1024, unreadableFiles)));
        unreadableFiles.OpenScoped(
                FanSubFileTypes.ReleasePages, releaseId, Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("image/png", [])));
        Assert.Equal(FanSubRejections.InvalidReleaseArchive,
            Rejection(await _bed.PublishReleaseWithFilesAsync(releaseId, edited.Id.Version, 1024, 1024 * 1024, unreadableFiles)));

        var oversized = await _bed.PublishReleaseAsync(releaseId, edited.Id.Version, 10 * 1024 * 1024, 32);
        Assert.Equal(FanSubRejections.ReleaseArchiveTooLarge, Rejection(oversized));
        Assert.DoesNotContain(_bed.Files.Attached, file => file.Type == FanSubFileTypes.ReleaseDownloads);

        var failingFiles = Substitute.For<IModuleFiles>();
        failingFiles.OpenScoped(
                FanSubFileTypes.ReleasePages,
                releaseId,
                Arg.Any<Guid>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<Option<IModuleFiles.FileContent>>(
                Some(new IModuleFiles.FileContent("image/png", TestImages.Png(16, 16)))));
        failingFiles.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
            .Returns(Guid.NewGuid());
        failingFiles.Attach(
                FanSubFileTypes.ReleaseDownloads,
                releaseId,
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new IOException("Archive storage is unavailable.")));
        await Assert.ThrowsAsync<IOException>(() => _bed.PublishReleaseWithFilesAsync(
            releaseId,
            edited.Id.Version,
            10 * 1024 * 1024,
            1024 * 1024,
            failingFiles));
        await using (var afterStorageFailure = _bed.Read())
        {
            var current = await new FanSubCatalogQueries(afterStorageFailure).FindRelease(releaseId);
            Assert.Equal(
                ReleaseStatus.Draft,
                current.Match(() => throw new InvalidOperationException(), item => item.Status));
            Assert.False(await afterStorageFailure.ReleaseArchiveRecords
                .AnyAsync(record => EF.Property<Guid>(record, VersionedColumns.Key) == releaseId
                                    && EF.Property<long>(record, VersionedColumns.Version) == edited.Id.Version + 1));
            Assert.DoesNotContain(await new NotificationStore(afterStorageFailure).Candidates(subscriber),
                item => item.TitleKey == "fansub.notifications.workRelease");
        }

        var published = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.PublishReleaseAsync(
                releaseId,
                edited.Id.Version,
                10 * 1024 * 1024,
                1024 * 1024,
                firstPage.Page.Id));
        Assert.Equal(edited.Id.Version + 1, published.Id.Version);
        Assert.Equal(
            FanSubRejections.ReleaseFrozen,
            Rejection(await _bed.PublishReleaseAsync(
                releaseId,
                published.Id.Version,
                10 * 1024 * 1024,
                1024 * 1024)));

        await using var context = _bed.Read();
        var releaseNotice = Assert.Single(await new NotificationStore(context).Candidates(subscriber),
            item => item.TitleKey == "fansub.notifications.workRelease");
        var workNotice = new ModuleNotification(releaseNotice.ModuleKey, releaseNotice.EventKey,
            releaseNotice.TitleKey, releaseNotice.Link, Some(subscriber),
            Some(FanSubModuleNames.TranslationReadGrant));
        Assert.True(await new FanSubNotificationAccess(context).CanReadForUser(subscriber, workNotice, default));
        Assert.False(await new FanSubNotificationAccess(context).CanReadForUser(Guid.NewGuid(), workNotice, default));
        Assert.DoesNotContain(await new NotificationStore(context).Candidates(unsubscribed),
            item => item.TitleKey == "fansub.notifications.workRelease");
        var release = await new FanSubCatalogQueries(context).FindRelease(releaseId);
        Assert.Equal(
            ReleaseStatus.Published,
            release.Match(() => throw new InvalidOperationException(), item => item.Status));

        var manifestRecord = await context.ReleaseArchiveRecords
            .SingleAsync(record => EF.Property<Guid>(record, VersionedColumns.Key) == releaseId
                                   && EF.Property<long>(record, VersionedColumns.Version) == published.Id.Version);
        var manifest = Assert.IsType<ReleaseArchiveManifest>(
            JsonSerializer.Deserialize<ReleaseArchiveManifest>(manifestRecord.ManifestJson));
        Assert.Equal(unitId, manifest.WorkUnitId);
        Assert.Equal(releaseId, manifest.ReleaseId);
        Assert.Equal(published.Id.Version, manifest.ReleaseVersion);
        Assert.Equal("en-US", manifest.Locale);

        var pages = await context.ReleasePages
            .Where(page => EF.Property<Guid>(page, "ReleaseId") == releaseId
                           && EF.Property<long>(page, "ReleaseVersion") == published.Id.Version)
            .OrderBy(page => page.Position)
            .Select(page => new
            {
                Id = EF.Property<Guid>(page, VersionedColumns.Key),
                page.FileName
            })
            .ToListAsync();
        Assert.Equal(pages.Select(page => page.Id), manifest.Pages.Select(page => page.Id));
        Assert.Equal(["01.png", "02.png"], manifest.Pages.Select(page => page.FileName));
        Assert.Single(await context.ReleaseChecklistItems
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == published.Id.Version)
            .ToListAsync());
        var publishedCredits = await context.ReleaseCredits
            .Where(credit => EF.Property<Guid>(credit, "ReleaseId") == releaseId
                             && EF.Property<long>(credit, "ReleaseVersion") == published.Id.Version)
            .ToListAsync();
        var publishedCredit = Assert.Single(publishedCredits, credit => credit.PersonName == "Translator");
        Assert.Equal(creditedAccountId, context.Entry(publishedCredit).Property<Guid?>("AccountId").CurrentValue);
        var publicProfile = await new FanSubProfileQueries(context).Find(creditedAccountId);
        var creditedProperty = Assert.Single(publicProfile.Properties);
        Assert.Equal(ipId, creditedProperty.Id);
        Assert.Equal(workId, Assert.Single(creditedProperty.Works).Id);
        var ipOnly = Assert.Single((await new FanSubProfileQueries(context).Find(ipOnlyAccountId)).Properties);
        Assert.Equal(ipId, ipOnly.Id);
        Assert.Empty(ipOnly.Works);
        Assert.Empty((await new FanSubProfileQueries(context).Find(Guid.NewGuid())).Properties);
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Success());
        var sections = await new FanSubProfileSectionProvider(new FanSubProfileQueries(context), http, authorization)
            .GetSections(creditedAccountId, default);
        var creditsSection = Assert.Single(sections);
        Assert.Equal("fansub.profile.credits", creditsSection.TitleKey);
        var propertyItem = Assert.Single(creditsSection.Items);
        Assert.Equal($"#/fansub/catalog/{ipId}", propertyItem.Url);
        Assert.Single(propertyItem.Children);

        var storedArchive = await _bed.Files.OpenScoped(
            FanSubFileTypes.ReleaseDownloads,
            releaseId,
            manifestRecord.FileId);
        var archiveBytes = storedArchive.Match(
            () => throw new InvalidOperationException("The published archive is not available in its release scope."),
            file => file.Bytes);
        using var zip = new ZipArchive(new MemoryStream(archiveBytes), ZipArchiveMode.Read);
        Assert.Equal(["01.png", "02.png"], zip.Entries.Select(entry => entry.FullName));

        var favourites = new FanSubFavourites(context);
        foreach (var (kind, id) in new[]
                 {
                     (FanSubFavouriteKinds.IntellectualProperty, ipId),
                     (FanSubFavouriteKinds.Work, workId),
                     (FanSubFavouriteKinds.WorkUnit, unitId)
                 })
        {
            Assert.True(await favourites.IsVisible(kind, id));
            await favourites.Add(creditedAccountId, kind, id);
            await favourites.Add(creditedAccountId, kind, id);
            Assert.True(await favourites.Has(creditedAccountId, kind, id));
        }
        Assert.Equal(1, await favourites.CountForProperty(ipId));
        Assert.Equal([creditedAccountId], await favourites.ListPropertyUsers(ipId, 0, 20));
        var savedFavourites = await favourites.ListForUser(creditedAccountId);
        Assert.Equal(3, savedFavourites.Count);
        Assert.All(savedFavourites, favourite => Assert.Equal(releaseId, favourite.ReleaseId.ToNullable()));
        var linkProvider = new FanSubContentLinkProvider(new FanSubCatalogQueries(context), http, authorization);
        var releaseTarget = new ContentLinkTarget(FanSubModuleNames.Key, "release", releaseId, published.Id.Version);
        Assert.Equal($"#/fansub/reader/{releaseId}",
            Assert.Single(await linkProvider.Resolve([releaseTarget], default)).Url);
        Assert.Equal($"#/fansub/reader/{releaseId}",
            Assert.Single(await linkProvider.Search("release", "en-US", 20, default)).Url);
        Assert.Empty(await favourites.ListForUser(Guid.NewGuid()));
        var anotherUser = Guid.NewGuid();
        await favourites.Add(anotherUser, FanSubFavouriteKinds.IntellectualProperty, ipId);
        Assert.Equal(2, await favourites.CountForProperty(ipId));
        var firstLikerPage = await favourites.ListPropertyUsers(ipId, 0, 1);
        var secondLikerPage = await favourites.ListPropertyUsers(ipId, 1, 1);
        Assert.NotEqual(Assert.Single(firstLikerPage), Assert.Single(secondLikerPage));
        await using (var hidden = _bed.Read())
        {
            hidden.HiddenContentIds = [ipId];
            var hiddenFavourites = new FanSubFavourites(hidden);
            Assert.False(await hiddenFavourites.IsVisible(FanSubFavouriteKinds.IntellectualProperty, ipId));
            Assert.Empty(await hiddenFavourites.ListForUser(creditedAccountId));
        }
        await favourites.Remove(creditedAccountId, FanSubFavouriteKinds.Work, workId);
        await favourites.Remove(creditedAccountId, FanSubFavouriteKinds.Work, workId);
        Assert.False(await favourites.Has(creditedAccountId, FanSubFavouriteKinds.Work, workId));
        var revision = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithCommandsAsync<ReleaseDraft, VersionedSaveResult>(commands =>
                commands.Update(releaseId, published.Id.Version, new ReleaseDraft(unitId, "en-US", "Revision"))));
        var revisionSubmission = Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.WithReleaseSubmissionCommandsAsync(commands =>
                commands.Submit(releaseId, revision.Id.Version, teamId, Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Saved>(await _bed.WithReleaseSubmissionCommandsAsync(commands =>
            commands.Review(revisionSubmission.Id.Key, revisionSubmission.Id.Version, Guid.NewGuid(),
                FanSubReleaseSubmissionStatus.Approved, None)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await _bed.PublishReleaseAsync(releaseId, revision.Id.Version, 10 * 1024 * 1024, 1024 * 1024));
        Assert.Equal(2, (await new NotificationStore(context).Candidates(subscriber))
            .Count(item => item.TitleKey == "fansub.notifications.workRelease"));
        Assert.True(await _bed.WithCommandsAsync<WorkUnitDraft, bool>(commands => commands.Delete(unitId)));
        Assert.Equal(ipId, Assert.Single(await favourites.ListForUser(creditedAccountId)).Id);
        Assert.False(await new FanSubNotificationAccess(context).CanReadForUser(subscriber, workNotice, default));
    }

    private static string Rejection(VersionedSaveResult result) =>
        Assert.IsType<VersionedSaveResult.Rejected>(result).Reason;

    private sealed class TestBed : IDisposable
    {
        private readonly SqliteConnection _connection = new("DataSource=:memory:");

        public TestBed()
        {
            _connection.Open();
            using var context = Read();
            TestDbContextFactory.InitializeSchema(context);
            context.EnsureBuiltInUsersAsync().GetAwaiter().GetResult();
        }

        public WebContextSqlite Read() =>
            new(new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(_connection).Options, WebToolsModules.Catalog);

        public WebContextSqlite Read(Action<string> log) =>
            new(new DbContextOptionsBuilder<WebContextSqlite>()
                .UseSqlite(_connection)
                .LogTo(log, [RelationalEventId.CommandExecuted])
                .Options, WebToolsModules.Catalog);

        public BehindDotHuContextSqlite ReadSite() =>
            new(new DbContextOptionsBuilder<BehindDotHuContextSqlite>()
                .UseSqlite(_connection)
                .Options, BehindDotHuToolsModules.Catalog);

        public WebContextSqlite Write() =>
            new(
                new DbContextOptionsBuilder<WebContextSqlite>()
                    .UseSqlite(_connection)
                    .AddInterceptors(new AuditSaveChangesInterceptor(
                        () => new FixedAuditActorProvider(AuditActor.Autonomous),
                        new FixedTimeProvider(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero))))
                    .Options,
                WebToolsModules.Catalog);

        public async Task<Guid> CreateAsync<TDraft>(TDraft draft)
        {
            var result = await SaveAsync(draft);
            return Assert.IsType<VersionedSaveResult.Saved>(result).Id.Key;
        }

        public async Task<VersionedSaveResult> SaveAsync<TDraft>(TDraft draft) =>
            await WithCommandsAsync<TDraft, VersionedSaveResult>(commands => commands.Create(draft));

        public async Task<VersionedSaveResult> SaveWorkGenreWithHiddenContentAsync(
            Guid workId,
            Guid genreId,
            Guid hiddenContentId)
        {
            await using var context = Write();
            context.HiddenContentIds = [hiddenContentId];
            return await new WorkGenreCommands(context).Create(new WorkGenreDraft(workId, genreId));
        }

        public async Task<TResult> WithCommandsAsync<TDraft, TResult>(
            Func<IVersionedCommands<TDraft>, Task<TResult>> action,
            Guid? hiddenContentId = null)
        {
            await using var context = Write();
            if (hiddenContentId is { } id)
            {
                context.HiddenContentIds = [id];
            }
            return await action(CommandsFor<TDraft>(context));
        }

        public async Task<VersionedSaveResult> DeleteChecklistItemExactAsync(
            Guid id,
            long expectedVersion,
            Guid releaseId,
            long releaseVersion)
        {
            await using var context = Write();
            return await new ReleaseChecklistItemCommands(context).DeleteExact(
                id,
                expectedVersion,
                releaseId,
                releaseVersion);
        }

        public async Task<VersionedSaveResult> DeleteTeamMembershipExactAsync(
            Guid id,
            long expectedVersion,
            Guid releaseId,
            long releaseVersion)
        {
            await using var context = Write();
            return await new ReleaseTeamMembershipCommands(context).DeleteExact(
                id,
                expectedVersion,
                releaseId,
                releaseVersion);
        }

        public async Task<TResult> WithRegistrationCommandsAsync<TResult>(
            Func<IFanSubTeamRegistrationCommands, Task<TResult>> action)
        {
            await using var context = Write();
            var teams = CommandsFor<FanSubTeamDraft>(context);
            return await action(new FanSubTeamRegistrationCommands(
                context, teams, TimeProvider.System, new NotificationStore(context)));
        }

        public async Task<TResult> WithReleaseSubmissionCommandsAsync<TResult>(
            Func<IFanSubReleaseSubmissionCommands, Task<TResult>> action)
        {
            await using var context = Write();
            return await action(new FanSubReleaseSubmissionCommands(context, TimeProvider.System, new NotificationStore(context)));
        }

        public async Task<TResult> WithTeamAccountLinkCommandsAsync<TResult>(
            Func<IFanSubTeamMemberAccountLinkCommands, Task<TResult>> action)
        {
            await using var context = Write();
            return await action(new FanSubTeamMemberAccountLinkCommands(context, TimeProvider.System, new NotificationStore(context)));
        }

        public async Task<TResult> WithWorkTeamAssignmentCommandsAsync<TResult>(
            Func<IFanSubWorkTeamAssignmentCommands, Task<TResult>> action)
        {
            await using var context = Write();
            return await action(new WorkTeamAssignmentCommands(context));
        }

        public async Task<IReadOnlyList<WorkTeamAssignmentListing>> ListWorkTeamAssignmentsAsync(Guid workId)
        {
            await using var context = Read();
            var page = await new FanSubWorkTeamAssignmentQueries(context).ListForWork(
                workId,
                new ListRequest(new Flipper(1, 100), None, None));
            return page.Results.GetOrElse([]).ToArray();
        }

        public async Task<ReleasePageUploadResult> UploadPageAsync(
            Guid releaseId,
            long releaseVersion,
            Guid teamId,
            Guid accountId,
            string fileName,
            byte[] image)
        {
            await using var context = Write();
            return await new ReleasePageCommands(
                    context,
                    Files,
                    new FanSubTeamMemberAccountLinkQueries(context))
                .Upload(
                    releaseId,
                    releaseVersion,
                    teamId,
                    accountId,
                    fileName,
                    image,
                    10 * 1024 * 1024,
                    ImageThumbnailExtensions.MaxPixels);
        }

        public async Task<VersionedSaveResult> AddDeliveryFileAsync(
            Guid releaseId,
            Guid teamId,
            Guid accountId,
            string fileName,
            byte[] content)
        {
            await using var context = Write();
            return await new ReleaseDeliveryCommands(
                    context,
                    Files,
                    new FanSubTeamMemberAccountLinkQueries(context))
                .AddFile(releaseId, 1, teamId, accountId, fileName, content, 1024);
        }

        public async Task<VersionedSaveResult> AddDeliveryLinkAsync(
            Guid releaseId,
            Guid teamId,
            Guid accountId,
            string name,
            string address)
        {
            await using var context = Write();
            return await new ReleaseDeliveryCommands(
                    context,
                    Files,
                    new FanSubTeamMemberAccountLinkQueries(context))
                .AddLink(releaseId, 1, teamId, accountId, name, address);
        }

        public async Task<ReleasePageImportResult> ImportPagesAsync(
            Guid releaseId,
            long releaseVersion,
            Guid teamId,
            Guid accountId,
            IReadOnlyList<ReleasePageImportFile> pages)
        {
            await using var context = Write();
            return await new ReleasePageCommands(
                    context,
                    Files,
                    new FanSubTeamMemberAccountLinkQueries(context))
                .Import(
                    releaseId,
                    releaseVersion,
                    teamId,
                    accountId,
                    pages,
                    10 * 1024 * 1024,
                    128 * 1024 * 1024,
                    500,
                    ImageThumbnailExtensions.MaxPixels);
        }

        public async Task<VersionedSaveResult> PublishReleaseAsync(
            Guid releaseId,
            long expectedVersion,
            int maximumPageBytes,
            long maximumArchiveBytes,
            Guid? hiddenContentId = null)
        {
            await using var context = Write();
            if (hiddenContentId.HasValue)
            {
                    context.HiddenContentIds = [hiddenContentId.Value];
            }
            return await new ReleaseCommands(context, Files, new NotificationStore(context)).Publish(
                    releaseId,
                    expectedVersion,
                    maximumPageBytes,
                    maximumArchiveBytes);
        }

        public async Task<VersionedSaveResult> PublishReleaseWithFilesAsync(
            Guid releaseId,
            long expectedVersion,
            int maximumPageBytes,
            long maximumArchiveBytes,
            IModuleFiles files)
        {
            await using var context = Write();
            return await new ReleaseCommands(context, files, new NotificationStore(context)).Publish(
                    releaseId,
                    expectedVersion,
                    maximumPageBytes,
                    maximumArchiveBytes);
        }

        public async Task<VersionedSaveResult> ReorderReleasePagesAsync(
            Guid releaseId,
            long releaseVersion,
            IReadOnlyList<ReleasePageOrderItem> pages)
        {
            await using var context = Write();
            return await new ReleasePageCommands(
                    context,
                    Files,
                    new FanSubTeamMemberAccountLinkQueries(context))
                .Reorder(releaseId, releaseVersion, pages);
        }

        public Task<VersionedSaveResult> ReorderReleasePagesLegacyAsync(
            Guid releaseId,
            long releaseVersion,
            IReadOnlyList<Guid> pageIds) =>
            WithReleasePageCommandsAsync(commands =>
                commands.ReorderLegacy(releaseId, releaseVersion, pageIds));

        public Task<VersionedSaveResult> DeleteReleasePageAsync(
            Guid releaseId,
            long releaseVersion,
            Guid pageId,
            long expectedPageVersion) =>
            WithReleasePageCommandsAsync(commands =>
                commands.DeleteDraftPage(releaseId, releaseVersion, pageId, expectedPageVersion));

        public Task<VersionedSaveResult> DeleteReleasePageObservedAsync(
            Guid releaseId,
            long releaseVersion,
            Guid pageId,
            long expectedPageVersion,
            long expectedLifecycleToken) =>
            WithReleasePageCommandsAsync(commands =>
                commands.DeleteDraftPageObserved(
                    releaseId, releaseVersion, pageId, expectedPageVersion, expectedLifecycleToken));

        public Task<VersionedSaveResult> DeleteReleasePageLegacyAsync(
            Guid releaseId,
            long releaseVersion,
            Guid pageId) =>
            WithReleasePageCommandsAsync(commands =>
                commands.DeleteDraftPageLegacy(releaseId, releaseVersion, pageId));

        public Task<VersionedSaveResult> RestoreReleasePageAsync(
            Guid releaseId,
            long releaseVersion,
            Guid pageId) =>
            WithReleasePageCommandsAsync(commands => commands.RestoreDraftPage(releaseId, releaseVersion, pageId));

        public Task<VersionedSaveResult> RestoreReleasePageObservedAsync(
            Guid releaseId,
            long releaseVersion,
            Guid pageId,
            long expectedPageVersion,
            long expectedLifecycleToken) =>
            WithReleasePageCommandsAsync(commands =>
                commands.RestoreDraftPageObserved(
                    releaseId, releaseVersion, pageId, expectedPageVersion, expectedLifecycleToken));

        public Task<HardDeleteResult> HardDeleteReleasePageAsync(Guid releaseId, Guid pageId) =>
            WithReleasePageCommandsAsync(commands => commands.HardDeletePage(releaseId, pageId));

        public Task<HardDeleteResult> HardDeleteReleasePageObservedAsync(
            Guid releaseId,
            long releaseVersion,
            Guid pageId,
            long expectedPageVersion,
            long expectedLifecycleToken) =>
            WithReleasePageCommandsAsync(commands =>
                commands.HardDeletePageObserved(
                    releaseId, releaseVersion, pageId, expectedPageVersion, expectedLifecycleToken));

        private async Task<TResult> WithReleasePageCommandsAsync<TResult>(
            Func<IFanSubReleasePageCommands, Task<TResult>> action)
        {
            await using var context = Write();
            return await action(new ReleasePageCommands(
                context,
                Files,
                new FanSubTeamMemberAccountLinkQueries(context)));
        }

        public Task<Option<IReadOnlyList<ReleasePageListing>>> ListReleasePagesAsync(
            Guid releaseId,
            long releaseVersion,
            DeletionState state = DeletionState.Active) =>
            WithContextAsync(context =>
                new FanSubReleasePageQueries(context).ListDraft(
                    releaseId, releaseVersion, CancellationToken.None, state));

        public Task<PagedResult<GenreListing>> ListGenresAsync(
            Option<string> search = default,
            DeletionState state = DeletionState.Active,
            bool includeLifecycleTokens = false) =>
            WithContextAsync(context => new FanSubGenreQueries(context).ListGenres(
                new ListRequest(new Flipper(1, 20), search, None),
                state,
                includeLifecycleTokens: includeLifecycleTokens));

        public Task<PagedResult<CatalogAliasListing>> ListCatalogAliasesAsync(
            CatalogAliasOwnerScope ownerScope,
            Guid ownerId,
            Option<Guid> hiddenOwnerId = default,
            DeletionState state = DeletionState.Active,
            bool includeLifecycleTokens = false) =>
            WithContextAsync(context =>
            {
                hiddenOwnerId.ForEach(id => context.HiddenContentIds = [id]);
                return new FanSubCatalogQueries(context).ListCatalogAliases(
                    ownerScope,
                    ownerId,
                    new ListRequest(new Flipper(1, 20), None, None),
                    state,
                    includeLifecycleTokens: includeLifecycleTokens);
            });

        public Task<PagedResult<WorkRelationshipListing>> ListWorkRelationshipsAsync(
            Guid workId,
            DeletionState state = DeletionState.Active,
            bool includeLifecycleTokens = false,
            Option<Guid> hiddenWorkId = default) =>
            WithContextAsync(context =>
            {
                hiddenWorkId.ForEach(id => context.HiddenContentIds = [id]);
                return new FanSubCatalogQueries(context).ListWorkRelationships(
                    workId,
                    new ListRequest(new Flipper(1, 20), None, None),
                    state,
                    includeLifecycleTokens: includeLifecycleTokens);
            });

        public Task<PagedResult<GenreAssignmentListing>> ListWorkAssignmentsAsync(
            Guid workId,
            DeletionState state = DeletionState.Active) =>
            WithContextAsync(context =>
                new FanSubGenreQueries(context).ListWorkAssignments(
                    workId,
                    new ListRequest(new Flipper(1, 20), None, None),
                    state));

        public Task<PagedResult<GenreAssignmentListing>> ListIntellectualPropertyAssignmentsAsync(Guid ipId) =>
            WithContextAsync(context =>
                new FanSubGenreQueries(context).ListIntellectualPropertyAssignments(
                    ipId,
                    new ListRequest(new Flipper(1, 20), None, None)));

        public Task<PagedResult<GenreListing>> ListEffectiveWorkGenresAsync(Guid workId, Option<Flipper> page = default) =>
            WithContextAsync(context =>
                new FanSubGenreQueries(context).ListEffectiveWorkGenres(
                    workId,
                    new ListRequest(
                        page.Match(() => new Flipper(1, 20), requestedPage => requestedPage),
                        None,
                        None)));

        public Task<PagedResult<WorkUnitListing>> ListWorkUnitsAsync(
            Guid workId,
            DeletionState state = DeletionState.Active,
            bool includeLifecycleTokens = false,
            Guid? hiddenContentId = null) =>
            WithContextAsync(context =>
            {
                if (hiddenContentId is { } id)
                {
                    context.HiddenContentIds = [id];
                }
                return new FanSubCatalogQueries(context).ListWorkUnits(
                    workId,
                    new ListRequest(new Flipper(1, 20), None, None),
                    state,
                    includeLifecycleTokens: includeLifecycleTokens);
            });

        public Task<PagedResult<TranslationWorkUnitListing>> ListTranslationWorkUnitsAsync(
            Option<string> search = default, int page = 1, int pageSize = 20) =>
            WithContextAsync(context =>
                new FanSubCatalogQueries(context).ListTranslationWorkUnits(
                    new ListRequest(new Flipper(page, pageSize), search, None)));

        public Task<Option<ReleaseListing>> FindReleaseAsync(Guid releaseId) =>
            WithContextAsync(context =>
                new FanSubCatalogQueries(context).FindRelease(releaseId));

        public Task<Option<FanSubTeamListing>> FindTeamAsync(Guid teamId) =>
            WithContextAsync(context =>
                new FanSubCatalogQueries(context).FindTeam(teamId));

        public Task<Option<FanSubTeamRegistrationListing>> FindTeamRegistrationAsync(Guid requestId) =>
            WithContextAsync(context =>
                new FanSubTeamRegistrationQueries(context).Find(requestId));

        public Task<Option<FanSubReleaseSubmissionListing>> FindReleaseSubmissionAsync(Guid submissionId) =>
            WithContextAsync(context =>
                new FanSubReleaseSubmissionQueries(context).Find(submissionId));

        public Task<bool> IsReleaseSubmittedAsync(Guid releaseId, long releaseVersion) =>
            WithContextAsync(context =>
                new FanSubReleaseSubmissionQueries(context).IsSubmitted(releaseId, releaseVersion));

        public Task<PagedResult<FanSubReleaseSubmissionListing>> ListReleaseSubmissionsAsync(
            Option<FanSubReleaseSubmissionStatus> status = default) =>
            WithContextAsync(context =>
                new FanSubReleaseSubmissionQueries(context).List(
                    new ListRequest(new Flipper(1, 20), None, None),
                    status));

        public Task<PagedResult<FanSubTeamRegistrationListing>> ListTeamRegistrationsAsync(
            Option<FanSubTeamRegistrationStatus> status = default) =>
            WithContextAsync(context =>
                new FanSubTeamRegistrationQueries(context).List(
                    new ListRequest(new Flipper(1, 20), None, None),
                    status));

        public Task<PagedResult<FanSubTeamListing>> ListTeamsAsync(Option<string> search = default) =>
            WithContextAsync(context =>
                new FanSubCatalogQueries(context).ListTeams(
                    new ListRequest(new Flipper(1, 20), search, None)));

        public Task<PagedResult<ReleaseListing>> ListReleasesAsync(Guid unitId, string locale) =>
            WithContextAsync(context =>
                new FanSubCatalogQueries(context).ListReleases(
                    new ListRequest(new Flipper(1, 20), None, None),
                    workUnitId: unitId,
                    locale: locale));

        public Task<PagedResult<ReleaseChecklistItemListing>> ListReleaseChecklistItemsAsync(
            Guid releaseId,
            long releaseVersion,
            Option<Guid> hiddenId = default) =>
            WithContextAsync(context =>
            {
                hiddenId.ForEach(id => context.HiddenContentIds = [id]);
                return new FanSubCatalogQueries(context).ListReleaseChecklistItems(
                    releaseId,
                    releaseVersion,
                    new ListRequest(new Flipper(1, 20), None, None));
            });

        public Task<Option<ReleaseChecklistProgress>> GetReleaseChecklistProgressAsync(Guid releaseId, long releaseVersion) =>
            WithContextAsync(context =>
                new FanSubCatalogQueries(context).GetReleaseChecklistProgress(releaseId, releaseVersion));

        public Task<PagedResult<ReleaseCreditListing>> ListReleaseCreditsAsync(Guid releaseId, long releaseVersion) =>
            WithContextAsync(context =>
                new FanSubCatalogQueries(context).ListReleaseCredits(
                    releaseId,
                    releaseVersion,
                    new ListRequest(new Flipper(1, 20), None, None)));

        public Task<PagedResult<ReleaseTeamMembershipListing>> ListReleaseTeamMembershipsAsync(
            Guid releaseId,
            long releaseVersion,
            Option<Guid> hiddenId = default) =>
            WithContextAsync(context =>
            {
                hiddenId.ForEach(id => context.HiddenContentIds = [id]);

                return new FanSubCatalogQueries(context).ListReleaseTeamMemberships(
                    releaseId,
                    releaseVersion,
                    new ListRequest(new Flipper(1, 20), None, None));
            });

        public Task<IReadOnlyList<AuditLabel>> GetAuditLabelsAsync(params Guid[] ids) =>
            WithContextAsync(context => new FanSubAuditLabelSource(context).LabelsAsync(ids));

        public async Task<(Guid IpId, Guid WorkId)> CreateOwnerChainAsync(
            string propertyName = "Example", string workName = "Adaptation")
        {
            var ipId = Guid.NewGuid();
            var workId = Guid.NewGuid();
            await using var context = Write();
            var property = new IntellectualProperty(propertyName, string.Empty);
            context.IntellectualProperties.Add(property);
            context.Entry(property).StampVersionedKey(ipId, 1);
            var work = new Work(workName, string.Empty, WorkKind.Manga);
            context.Works.Add(work);
            context.Entry(work).StampVersionedKey(workId, 1);
            context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = ipId;
            await context.SaveChangesAsync();
            return (ipId, workId);
        }

        private async Task<TResult> WithContextAsync<TResult>(Func<WebContextSqlite, Task<TResult>> action)
        {
            await using var context = Read();
            return await action(context);
        }

        public FakeModuleFiles Files { get; } = new();

        private IVersionedCommands<TDraft> CommandsFor<TDraft>(WebContextSqlite context) =>
            (IVersionedCommands<TDraft>)(object)(typeof(TDraft).Name switch
            {
                nameof(GenreDraft) => new GenreCommands(context),
                nameof(CatalogAliasDraft) => new CatalogAliasCommands(context),
                nameof(IntellectualPropertyGenreDraft) => new IntellectualPropertyGenreCommands(context),
                nameof(WorkGenreDraft) => new WorkGenreCommands(context),
                nameof(IntellectualPropertyDraft) => new IntellectualPropertyCommands(
                    context,
                    Substitute.For<IModuleFiles>()),
                nameof(WorkDraft) => new WorkCommands(context, Files),
                nameof(WorkGroupDraft) => new WorkGroupCommands(context, Files),
                nameof(WorkUnitDraft) => new WorkUnitCommands(context, Files),
                nameof(WorkRelationshipDraft) => new WorkRelationshipCommands(context),
                nameof(ReleaseDraft) => new ReleaseCommands(context, Files, new NotificationStore(context)),
                nameof(ReleaseChecklistItemDraft) => new ReleaseChecklistItemCommands(context),
                nameof(ReleaseCreditDraft) => new ReleaseCreditCommands(context),
                nameof(FanSubTeamDraft) => new FanSubTeamCommands(context, Files),
                nameof(ReleaseTeamMembershipDraft) => new ReleaseTeamMembershipCommands(context),
                _ => throw new InvalidOperationException(typeof(TDraft).Name)
            });

        public void Dispose() => _connection.Dispose();
    }
}
