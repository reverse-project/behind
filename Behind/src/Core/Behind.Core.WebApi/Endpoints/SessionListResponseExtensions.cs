using Behind.Common;
using Behind.Core.Database;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public static class SessionListResponseExtensions
{
    extension(ISessionQueries.SessionSummary summary)
    {
        private SessionListItem ToItem(Guid currentSessionId, Option<DateTimeOffset> endedAt) =>
            new(
                summary.Id,
                summary.Id == currentSessionId,
                summary.StartedAt,
                summary.LastActiveAt,
                summary.ExpiresAt,
                endedAt.Match<DateTimeOffset?>(() => null, value => value),
                summary.SignedOut,
                summary.RemoteAddress,
                summary.UserAgent);
    }

    extension(PagedResult<ISessionQueries.SessionSummary> page)
    {
        public SessionPage ToActivePage(Guid currentSessionId) =>
            page.ToPage(summary => summary.ToItem(currentSessionId, None));

        public SessionPage ToEndedPage(Guid currentSessionId) =>
            page.ToPage(summary => summary.ToItem(
                currentSessionId, Some(summary.SignedOutAt.GetOrElse(summary.ExpiresAt))));

        private SessionPage ToPage(Func<ISessionQueries.SessionSummary, SessionListItem> toItem) =>
            new(
                page.Total,
                page.Page,
                page.PageCount,
                page.PageSize,
                page.Results.Match(
                    () => (IReadOnlyList<SessionListItem>)[],
                    results => results.Select(toItem).ToList()));
    }

    extension(ISessionQueries.UserSessions sessions)
    {
        public SessionListResponse ToResponse(Guid currentSessionId) =>
            new(currentSessionId, sessions.Active.ToActivePage(currentSessionId), sessions.Ended.ToEndedPage(currentSessionId));
    }
}
