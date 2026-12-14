using Behind.Common;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi;

public sealed class PrivateMessageReportEvidenceSource(
    PrivateMessageStore store, IModuleIdentity identity, IAuthorizationService authorization) : IReportEvidenceSource
{
    public string SourceType => "privateMessage";

    public async Task<Option<ReportEvidence>> Find(HttpContext http, Guid sourceId, CancellationToken cancellationToken)
    {
        var viewer = await identity.UserId(http);
        if (viewer.IsNone()
            || !await authorization.HoldsGrantAsync(http.User, GrantName.Of(GrantArea.PrivateMessage, GrantAction.Read)))
        {
            return None;
        }
        var viewerId = viewer.Match(() => throw new InvalidOperationException(), value => value);

        var systemModerator = await authorization.HoldsGrantAsync(http.User,
            GrantName.Of(GrantArea.PrivateMessageModeration, GrantAction.Manage));
        var reportModerator = await authorization.HoldsGrantAsync(http.User, GrantName.Of(GrantArea.Report, GrantAction.Manage));
        var evidence = await store.FindEvidence(viewerId, sourceId, systemModerator, reportModerator, cancellationToken);
        return evidence.Match<Option<ReportEvidence>>(
            () => None,
            value => Some(new ReportEvidence(SourceType, sourceId, value.AuthorId, value.Content)));
    }
}
