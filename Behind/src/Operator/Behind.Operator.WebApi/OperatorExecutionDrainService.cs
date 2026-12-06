using Behind.Operator.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Behind.Operator.WebApi;

internal sealed class OperatorExecutionDrainService(
    OperatorInProcessExecutionDrain drain,
    IHostApplicationLifetime lifetime) : IHostedService, IDisposable
{
    private CancellationTokenRegistration _stopping;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stopping = lifetime.ApplicationStopping.Register(() => _ = drain.CloseAndDrainAsync());
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => drain.CloseAndDrainAsync(cancellationToken);

    public void Dispose() => _stopping.Dispose();
}

internal sealed class OperatorExecutionDrainFilter(OperatorInProcessExecutionDrain drain) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var execution = drain.TryTrack(() => next(context).AsTask());
        return await execution.Match(
            () => Task.FromResult<object?>(Results.StatusCode(StatusCodes.Status503ServiceUnavailable)),
            task => task);
    }
}
