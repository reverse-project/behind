using Behind.Common;
using Behind.Common.WebApi;
using Behind.Common.Modules;
using Behind.Forum.Common;
using Behind.Forum.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Forum.WebApi;

public sealed class ForumReportEvidenceSource(
    ForumQueries queries, IAuthorizationService authorization, ModuleAvailability availability) : IReportEvidenceSource
{
    public string SourceType => "forumPost";

    public async Task<Option<ReportEvidence>> Find(HttpContext http, Guid sourceId, CancellationToken cancellationToken)
    {
        if (!availability.IsEnabled(ForumNames.Key)
            || !await authorization.HoldsGrantAsync(http.User, ForumNames.Read))
        {
            return None;
        }

        var post = await queries.PublicPost(sourceId, cancellationToken);
        return post.Match<Option<ReportEvidence>>(
            () => None,
            value => Some(new ReportEvidence(SourceType, sourceId, value.Entity.AuthorId, value.Entity.Post.Body)));
    }
}
