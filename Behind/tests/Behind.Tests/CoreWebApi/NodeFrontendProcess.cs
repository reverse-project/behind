using System.Diagnostics;

namespace Behind.Tests.CoreWebApi;

internal static class NodeFrontendProcess
{
    public static Task WaitForExitAsync(Process process)
    {
        return WaitForExitAsync(process, TimeSpan.FromSeconds(30));
    }

    public static async Task WaitForExitAsync(Process process, TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            using var cleanupDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(cleanupDeadline.Token);
            throw new TimeoutException($"Node process exceeded {timeout}.");
        }
    }
}
