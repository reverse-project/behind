using System.Diagnostics;

namespace Behind.Tests.CoreWebApi;

public class NodeFrontendProcessTests
{
    [Fact]
    public async Task TimeoutKillsTheProcess()
    {
        var start = new ProcessStartInfo("node") { UseShellExecute = false };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add("setInterval(() => {}, 1000)");
        using var process = Process.Start(start);
        Assert.NotNull(process);

        await Assert.ThrowsAsync<TimeoutException>(() => NodeFrontendProcess.WaitForExitAsync(process, TimeSpan.FromSeconds(1)));
        Assert.True(process.HasExited);
    }
}
