using System.Diagnostics;
using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.Logging;

public static class CorrelationContext
{
    public const string TelemetryAttribute = "correlation.id";

    private static readonly AsyncLocal<Option<string>> Ambient = new();

    public static string ProcessId { get; } = Guid.CreateVersion7().ToString();

    public static string Current => Ambient.Value.GetOrElse(ProcessId);

    public static IDisposable Begin(string correlationId)
    {
        var scope = new Scope(Ambient.Value);
        Ambient.Value = Some(correlationId);
        Activity.Current?.SetTag(TelemetryAttribute, correlationId);
        return scope;
    }

    private sealed record Scope(Option<string> Previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = Previous;
    }
}
