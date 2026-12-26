using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.FanSub.Common;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubWorkflowRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubWorkflowEndpoints()
        {
            var registrations = application.MapGroup("/fansub")
                .WithTags("Team registration");
            registrations.MapPost("/team-registration-requests", FanSubTeamRegistrationEndpoints.Submit)
                .WithSummary("Submit the signed-in user's team profile for registration review.")
                .Produces<TeamRegistrationSubmissionResponse>()
                .Produces(400).Produces(401).Produces<VersionedConflictResponse>(409)
                .RequireAuthorization()
                .AddEndpointFilter<DataAnnotationValidationFilter<SubmitTeamRegistrationRequest>>();
            registrations.MapGet("/manage/team-registration-requests", FanSubTeamRegistrationEndpoints.List)
                .WithSummary("List team registration requests for moderation.")
                .Produces<TeamRegistrationsResponse>()
                .RequireAuthorization(FanSubModuleNames.TeamRegistrationModerationGrant);
            registrations.MapGet("/manage/team-registration-requests/{id:guid}", FanSubTeamRegistrationEndpoints.Find)
                .WithSummary("Read a team registration request for moderation.")
                .Produces<TeamRegistrationResponse>()
                .Produces(404)
                .RequireAuthorization(FanSubModuleNames.TeamRegistrationModerationGrant);
            registrations.MapPost("/manage/team-registration-requests/{id:guid}/review", FanSubTeamRegistrationEndpoints.Review)
                .WithSummary("Approve or reject a team registration request.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamRegistrationModerationGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReviewTeamRegistrationRequest>>();
            registrations.MapPost("/manage/team-registration-requests/{id:guid}/current-profile-review", FanSubTeamRegistrationEndpoints.RequestCurrentProfileReview)
                .WithSummary("Queue the current team profile for registration review.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamRegistrationModerationGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<RequestCurrentTeamProfileReview>>();

            var submissions = application.MapGroup("/fansub")
                .WithTags("Release submissions");
            submissions.MapGet("/manage/release-submissions", FanSubReleaseSubmissionEndpoints.List)
                .WithSummary("List release submissions for moderation.")
                .Produces<ReleaseSubmissionsResponse>()
                .RequireAuthorization(FanSubModuleNames.ReleaseSubmissionModerationGrant);
            submissions.MapGet("/manage/release-submissions/{id:guid}", FanSubReleaseSubmissionEndpoints.Find)
                .WithSummary("Read a release submission for moderation.")
                .Produces<ReleaseSubmissionResponse>()
                .Produces(404)
                .RequireAuthorization(FanSubModuleNames.ReleaseSubmissionModerationGrant);
            submissions.MapPost("/manage/release-submissions/{id:guid}/review", FanSubReleaseSubmissionEndpoints.Review)
                .WithSummary("Request changes, approve or reject a release submission.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.ReleaseSubmissionModerationGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReviewReleaseSubmissionRequest>>();

            var accountLinks = application.MapGroup("/fansub")
                .WithTags("Team member account links");
            accountLinks.MapGet(
                    "/manage/team-accounts",
                    FanSubTeamMemberAccountLinkEndpoints.SearchAccounts)
                .WithSummary("Search public account labels for team membership assignment.")
                .Produces<TeamAccountChoicesResponse>()
                .Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant);
            accountLinks.MapGet(
                    "/manage/teams/{teamId:guid}/account-links",
                    FanSubTeamMemberAccountLinkEndpoints.ListForTeam)
                .WithSummary("List the latest account links across a team's profile versions.")
                .Produces<TeamMemberAccountLinksResponse>()
                .Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant);
            accountLinks.MapPost(
                    "/manage/teams/{teamId:guid}/account-links/assign",
                    FanSubTeamMemberAccountLinkEndpoints.AssignDirect)
                .WithSummary("Assign an account to a team roster entry immediately.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<AssignTeamMemberAccountLinkRequest>>();
            accountLinks.MapPost(
                    "/manage/teams/{teamId:guid}/account-links/{id:guid}/remove",
                    FanSubTeamMemberAccountLinkEndpoints.RemoveDirect)
                .WithSummary("Remove a team account assignment immediately while retaining its history.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<RemoveManagedTeamMemberAccountLinkRequest>>();
            accountLinks.MapPost(
                    "/manage/teams/{teamId:guid}/account-links",
                    FanSubTeamMemberAccountLinkEndpoints.Request)
                .WithSummary("Request a link between the signed-in account and a team roster entry.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<RequestTeamMemberAccountLinkRequest>>();
            accountLinks.MapPost(
                    "/manage/team-member-account-links/{id:guid}/remove",
                    FanSubTeamMemberAccountLinkEndpoints.RequestRemoval)
                .WithSummary("Request removal of a team member account link.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<RemoveTeamMemberAccountLinkRequest>>();
            accountLinks.MapGet(
                    "/manage/team-member-account-links",
                    FanSubTeamMemberAccountLinkEndpoints.ListForModeration)
                .WithSummary("List team member account link requests for moderation.")
                .Produces<TeamMemberAccountLinksResponse>()
                .RequireAuthorization(FanSubModuleNames.TeamMemberAccountModerationGrant);
            accountLinks.MapGet(
                    "/manage/team-member-account-links/{id:guid}",
                    FanSubTeamMemberAccountLinkEndpoints.Find)
                .WithSummary("Read a team member account link request.")
                .Produces<TeamMemberAccountLinkResponse>()
                .Produces(404)
                .RequireAuthorization(FanSubModuleNames.TeamMemberAccountModerationGrant);
            accountLinks.MapPost(
                    "/manage/team-member-account-links/{id:guid}/review",
                    FanSubTeamMemberAccountLinkEndpoints.Review)
                .WithSummary("Approve or reject a link or its removal request.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamMemberAccountModerationGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReviewTeamMemberAccountLinkRequest>>();
        }
    }
}
