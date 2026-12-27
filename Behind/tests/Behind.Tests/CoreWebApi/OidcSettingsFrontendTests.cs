using System.Diagnostics;

namespace Behind.Tests.CoreWebApi;

public class OidcSettingsFrontendTests
{
    [Theory]
    [InlineData("OidcSettingsFrontend.test.js")]
    [InlineData("OpenTelemetrySettingsFrontend.test.js")]
    public async Task SettingsEditorsWork(string scriptName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var script = Path.Combine(directory.FullName, "CoreWebApi", scriptName);
        var frontend = Path.GetFullPath(Path.Combine(directory.FullName, "../../src/Core/Behind.Core.WebApi/Frontend"));
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(script);
        start.ArgumentList.Add(frontend);
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }
}
