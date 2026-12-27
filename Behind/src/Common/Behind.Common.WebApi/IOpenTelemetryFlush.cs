namespace Behind.Common.WebApi;

public interface IOpenTelemetryFlush
{
    bool ForceFlush(int timeoutMilliseconds);
}
