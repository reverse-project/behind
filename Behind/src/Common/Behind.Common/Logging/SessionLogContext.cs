using Behind.Common;

namespace Behind.Common.Logging;

public sealed record SessionLogInformation(
    string Locale,
    Option<Guid> SessionId,
    Option<Guid> UserId,
    Option<Guid> ImpersonatorId);

public static class SessionLogContext
{
    private static readonly AsyncLocal<Option<SessionLogInformation>> Ambient = new();

    public static Option<SessionLogInformation> Current => Ambient.Value;

    public static IDisposable Begin(SessionLogInformation information)
    {
        var scope = new Scope(Ambient.Value);
        Ambient.Value = information;
        return scope;
    }

    private sealed record Scope(Option<SessionLogInformation> Previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = Previous;
    }
}
