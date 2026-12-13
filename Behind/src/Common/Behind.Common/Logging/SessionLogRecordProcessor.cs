using Behind.Common;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Behind.Common.Logging;

public sealed class SessionLogRecordProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        var current = SessionLogContext.Current;
        if (current.IsNone())
        {
            return;
        }
        var session = current.Match(
            () => throw new InvalidOperationException("The session log context is unavailable."),
            value => value);

        var attributes = (data.Attributes ?? []).Where(attribute => attribute.Key is not
            ("session.locale" or "session.id" or "user.id" or "session.impersonated" or "session.impersonator.id"))
            .ToList();
        attributes.Add(new("session.locale", session.Locale));
        session.SessionId.Match(
            () =>
            {
            },
            sessionId =>
            {
                attributes.Add(new("session.id", sessionId.ToString()));
                attributes.Add(new("session.impersonated", session.ImpersonatorId.IsSome()));
            });
        session.UserId.Match(
            () =>
            {
            },
            userId =>
            {
                attributes.Add(new("user.id", userId.ToString()));
            });
        session.ImpersonatorId.Match(
            () =>
            {
            },
            impersonatorId =>
            {
                attributes.Add(new("session.impersonator.id", impersonatorId.ToString()));
            });
        data.Attributes = attributes;
    }
}
