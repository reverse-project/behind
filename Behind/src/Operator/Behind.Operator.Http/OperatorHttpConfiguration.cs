namespace Behind.Operator.Http;

public sealed record OperatorHttpConfiguration
{
    public int TimeoutMilliseconds { get; init; } = 30000;
    public int MaximumResponseBytes { get; init; } = 1048576;
    public int MaximumRequestBytes { get; init; } = 1048576;
    public int MaximumResponseHeadersKilobytes { get; init; } = 32;
    public int MaximumRequestHeaders { get; init; } = 32;
    public int MaximumRequestHeaderBytes { get; init; } = 16384;
    public int MaximumRequestHeaderValueBytes { get; init; } = 4096;
    public int MaximumAuthorizationBytes { get; init; } = 4096;
}
