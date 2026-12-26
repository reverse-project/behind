using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

public sealed record ReviewReleaseSubmissionRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: EnumDataType(typeof(FanSubReleaseSubmissionStatus))] FanSubReleaseSubmissionStatus Decision,
    [property: MaxLength(FanSubReleaseSubmission.MaxDecisionNoteLength)] string? Note);

public sealed record ReleaseSubmissionResponse(
    Guid Id,
    long Version,
    Guid ReleaseId,
    long ReleaseVersion,
    Guid WorkUnitId,
    string WorkUnitName,
    Guid WorkId,
    string WorkName,
    string Locale,
    ReleaseStatus ReleaseStatus,
    string ReleaseDescription,
    Guid SubmitterTeamId,
    long SubmitterTeamVersion,
    string SubmitterTeamFullName,
    string SubmitterTeamShortCode,
    Guid SubmittedBy,
    FanSubReleaseSubmissionStatus Status,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? DecisionNote,
    bool IsCurrentDraft);

public sealed record ReleaseSubmissionsResponse(PageResponse<ReleaseSubmissionResponse> Submissions);

public static class FanSubReleaseSubmissionEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> List(
        HttpContext httpContext,
        IFanSubReleaseSubmissionQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] FanSubReleaseSubmissionStatus? status = null,
        [FromQuery] string? search = null,
        [FromQuery] string? locale = null,
        CancellationToken cancellationToken = default)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var submissions = await queries.List(
            CreateListRequest(page, pageSize, search),
            status.ToOption(),
            cancellationToken,
            locale.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength));
        return Results.Json(new ReleaseSubmissionsResponse(
            submissions.ToPageResponse(ToResponse)));
    }

    [IgnoreETag]
    public static async Task<IResult> Find(
        Guid id,
        HttpContext httpContext,
        IFanSubReleaseSubmissionQueries queries,
        CancellationToken cancellationToken = default)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await queries.Find(id, cancellationToken))
            .Match(
                () => Results.NotFound(),
                submission => Results.Json(ToResponse(submission)));
    }

    [IgnoreETag]
    public static async Task<IResult> Review(
        Guid id,
        ReviewReleaseSubmissionRequest request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IFanSubReleaseSubmissionCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var reviewerId = (await identity.UserId(httpContext)).ToNullable();
        if (reviewerId is null)
        {
            return Results.Unauthorized();
        }

        return (await commands.Review(
            id,
            request.ExpectedVersion,
            reviewerId.Value,
            request.Decision,
            request.Note.ToOption(),
            httpContext.RequestAborted)).ToResult();
    }

    private static ListRequest CreateListRequest(int? page, int? pageSize, string? search) =>
        new(
            Flipper.Create(
                page.ToOption(),
                pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize,
                ManagedListExtensions.MaxPageSize),
            search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength),
            None);

    private static ReleaseSubmissionResponse ToResponse(FanSubReleaseSubmissionListing submission) =>
        new(
            submission.Id,
            submission.Version,
            submission.ReleaseId,
            submission.ReleaseVersion,
            submission.WorkUnitId,
            submission.WorkUnitName,
            submission.WorkId,
            submission.WorkName,
            submission.Locale,
            submission.ReleaseStatus,
            submission.ReleaseDescription,
            submission.SubmitterTeamId,
            submission.SubmitterTeamVersion,
            submission.SubmitterTeamFullName,
            submission.SubmitterTeamShortCode,
            submission.SubmittedBy,
            submission.Status,
            submission.ReviewedBy.ToNullable(),
            submission.ReviewedAt.ToNullable(),
            submission.DecisionNote.ToNullable(),
            submission.IsCurrentDraft);
}
