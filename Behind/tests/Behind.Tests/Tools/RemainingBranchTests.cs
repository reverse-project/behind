using System.CommandLine;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using Behind.Common.Modules;
using Behind.Common.Security;
using Behind.Core.Common.Configuration;
using Behind.Core.Tools;
using Xunit.Sdk;

namespace Behind.Tests.Tools;

[CollectionDefinition("Global process state", DisableParallelization = true)]
public sealed class GlobalProcessStateCollection
{
}

[Collection("Global process state")]
public sealed class RemainingBranchTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Environment.CurrentDirectory,
        ".test-data",
        $"tools-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("input-secret", "input-secret")]
    [InlineData("", "")]
    [InlineData("  secret  \r\nsecond", "  secret  ")]
    public void ReadSecret_ReadsRedirectedInputAndReturnsEmptyAtEndOfInput(string input, string expected)
    {
        var readRedirectedSecret = typeof(CommandLineService).GetMethod(
            "ReadRedirectedSecret",
            BindingFlags.NonPublic | BindingFlags.Static)!;

        Assert.Equal(expected, (string)readRedirectedSecret.Invoke(null, [new StringReader(input)])!);
    }

    [Fact]
    public void ReleaseNotesCommand_ReadsSelectedReleaseFromProvidedFile()
    {
        Directory.CreateDirectory(_directory);
        string changelogPath = Path.Combine(_directory, "changelog.json");
        File.WriteAllText(changelogPath, """
            [
              { "version": "2.0.0", "date": "2026-12-01", "changes": [] },
              { "version": "1.0.0", "date": "2026-11-01", "changes": [] }
            ]
            """);

        var root = new RootCommand().AddReleaseNotesCommands();
        using var output = new StringWriter();
        TextWriter original = Console.Out;
        try
        {
            Console.SetOut(output);
            int exitCode = root.Parse(["release-notes", "--changelog", changelogPath, "--version", "1.0.0"]).Invoke();

            Assert.Equal(0, exitCode);
            Assert.Contains("## v1.0.0 (2026-11-01)", output.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Fact]
    public void ReleaseNotesCommand_ReportsInvalidJsonAndReturnsFailureExitCode()
    {
        Directory.CreateDirectory(_directory);
        string changelogPath = Path.Combine(_directory, "invalid.json");
        File.WriteAllText(changelogPath, "{");

        var root = new RootCommand().AddReleaseNotesCommands();
        using var error = new StringWriter();
        TextWriter original = Console.Error;
        try
        {
            Console.SetError(error);

            int exitCode = root.Parse(["release-notes", "--changelog", changelogPath]).Invoke();

            Assert.Equal(1, exitCode);
            Assert.Contains("Error:", error.ToString());
        }
        finally
        {
            Console.SetError(original);
        }
    }

    [Fact]
    public void ReleaseNotesCommand_ReportsInvalidChangelogDataAndReturnsFailure()
    {
        Directory.CreateDirectory(_directory);
        string changelogPath = Path.Combine(_directory, "invalid-data.json");
        File.WriteAllText(changelogPath, "{}");

        var root = new RootCommand().AddReleaseNotesCommands();
        using var error = new StringWriter();
        TextWriter original = Console.Error;
        try
        {
            Console.SetError(error);

            int exitCode = root.Parse(["release-notes", "--changelog", changelogPath]).Invoke();

            Assert.Equal(1, exitCode);
            Assert.Contains("The changelog must be a non-empty JSON array.", error.ToString());
        }
        finally
        {
            Console.SetError(original);
        }
    }

    [Fact]
    public void ReleaseNotesCommand_ReportsMissingChangelogAndReturnsFailureExitCode()
    {
        var root = new RootCommand().AddReleaseNotesCommands();
        using var error = new StringWriter();
        TextWriter original = Console.Error;
        try
        {
            Console.SetError(error);

            int exitCode = root.Parse(["release-notes", "--changelog", Path.Combine(_directory, "missing.json")]).Invoke();

            Assert.Equal(1, exitCode);
            Assert.Contains("Error:", error.ToString());
        }
        finally
        {
            Console.SetError(original);
        }
    }

    [Fact]
    public void ReleaseNotesCommand_ReportsInvalidChangelogPathAndReturnsFailureExitCode()
    {
        var root = new RootCommand().AddReleaseNotesCommands();
        using var error = new StringWriter();
        TextWriter original = Console.Error;
        try
        {
            Console.SetError(error);

            int exitCode = root.Parse(["release-notes", "--changelog", ""]).Invoke();

            Assert.Equal(1, exitCode);
            Assert.Contains("Error:", error.ToString());
        }
        finally
        {
            Console.SetError(original);
        }
    }

    [Fact]
    public void ReleaseNotesCommand_UsesDefaultChangelogPathUnderBehindDirectory()
    {
        string originalDirectory = Environment.CurrentDirectory;
        string testRoot = Path.Combine(_directory, "working");
        string changelogPath = Path.Combine(
            testRoot,
            "Behind",
            "src",
            "Core",
            "Behind.Core.WebApi",
            "Frontend",
            "changelog.json");
        Directory.CreateDirectory(Path.GetDirectoryName(changelogPath)!);
        File.WriteAllText(changelogPath, """
            [{ "version": "3.0.0", "date": "2026-12-01", "changes": [] }]
            """);

        using var output = new StringWriter();
        TextWriter originalOutput = Console.Out;
        try
        {
            Environment.CurrentDirectory = testRoot;
            Console.SetOut(output);
            int exitCode = new RootCommand()
                .AddReleaseNotesCommands()
                .Parse(["release-notes"])
                .Invoke();

            Assert.Equal(0, exitCode);
            Assert.Contains("## v3.0.0 (2026-12-01)", output.ToString());
        }
        finally
        {
            Environment.CurrentDirectory = originalDirectory;
            Console.SetOut(originalOutput);
        }
    }

    [Fact]
    public void Generate_RejectsEmptyOrNonArrayChangelogs()
    {
        Assert.Throws<InvalidDataException>(() => ReleaseNotesGenerator.Generate("{}"));
        Assert.Throws<InvalidDataException>(() => ReleaseNotesGenerator.Generate("[]"));
    }

    [Theory]
    [InlineData("""[{"version":"1.0.0","date":"2026-01-01","changes":{}}]""")]
    [InlineData("""[{"version":"1.0.0","date":"2026-01-01","changes":[{"type":"","text":"x"}]}]""")]
    [InlineData("""[{"version":"1.0.0","date":"2026-01-01","changes":[{"type":"added","text":"  "}]}]""")]
    [InlineData("""[{"version":"","date":"2026-01-01","changes":[]}]""")]
    [InlineData("""[{"version":"1.0.0","changes":[]}]""")]
    [InlineData("""[{"version":"1.0.0","date":false,"changes":[]}]""")]
    [InlineData("""[{"version":"1.0.0","date":"2026-01-01","changes":[null]}]""")]
    public void Generate_RejectsMalformedReleaseAndChangeFields(string changelog)
    {
        Assert.Throws<InvalidDataException>(() => ReleaseNotesGenerator.Generate(changelog));
    }

    [Fact]
    public void Generate_SearchesPastInvalidReleaseEntriesForRequestedVersion()
    {
        const string changelog = """
            [
              null,
              { "version": 1.0, "date": "2026-01-01", "changes": [] },
              { "date": "2026-01-02", "changes": [] },
              { "version": "1.0.0", "date": "2026-01-03", "changes": [] }
            ]
            """;

        string markdown = ReleaseNotesGenerator.Generate(changelog, "1.0.0");

        Assert.Contains("## v1.0.0 (2026-01-03)", markdown);
    }

    [Fact]
    public void Generate_EscapesBackslashesAndCarriageReturnsInMarkdownCells()
    {
        const string changelog = """
            [
              {
                "version": "1.0.0",
                "date": "2026-01-01",
                "changes": [{ "type": "added", "text": "C:\\temp\r\nLine | one" }]
              }
            ]
            """;

        string markdown = ReleaseNotesGenerator.Generate(changelog);

        Assert.Contains(@"| Added | C:\\temp  Line \| one |", markdown);
    }

    [Fact]
    public void StartupArtifactPlanAction_AccountsForExistingOwnedPathsAndFlags()
    {
        Directory.CreateDirectory(_directory);
        string configPath = Path.Combine(_directory, "config.json");
        string secondPath = Path.Combine(_directory, "second.pfx");
        var artifact = new StartupArtifact(configPath, [configPath, secondPath], () => new StartupRendering("", []));

        Assert.Equal(StartupArtifactAction.Generate, artifact.PlanAction(force: false, skipExisting: false));

        File.WriteAllText(configPath, "{}");
        Assert.Equal(StartupArtifactAction.Conflict, artifact.PlanAction(force: false, skipExisting: true));
        Assert.Equal(StartupArtifactAction.Replace, artifact.PlanAction(force: true, skipExisting: true));

        File.WriteAllText(secondPath, "certificate");
        Assert.Equal(StartupArtifactAction.Skip, artifact.PlanAction(force: false, skipExisting: true));
    }

    [Fact]
    public void StartupArtifactPlanAction_DoesNotSkipWhenOnlyASecondaryOwnedPathExists()
    {
        Directory.CreateDirectory(_directory);
        string configPath = Path.Combine(_directory, "config.json");
        string certificatePath = Path.Combine(_directory, "certificate.pfx");
        var artifact = new StartupArtifact(configPath, [configPath, certificatePath], () => new StartupRendering("", []));
        File.WriteAllText(certificatePath, "orphaned certificate");

        Assert.Equal(StartupArtifactAction.Conflict, artifact.PlanAction(force: false, skipExisting: true));
        Assert.Equal(StartupArtifactAction.Replace, artifact.PlanAction(force: true, skipExisting: true));

        File.Delete(certificatePath);
        Assert.Equal(StartupArtifactAction.Generate, artifact.PlanAction(force: true, skipExisting: true));
    }

    [Fact]
    public async Task CommandLineService_GeneratesTotpSecrets()
    {
        var result = await RunToolsAsync("secret", "generate", "--type", "totp");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("To security.json as a secret key value: totp://", result.Output);
        Assert.Contains("otpauth://totp/", result.Output);
        string configurationLine = Assert.Single(result.Output.Split('\n'),
            line => line.StartsWith("To security.json as a secret key value: totp://", StringComparison.Ordinal));
        string encoded = configurationLine.Trim().Split("totp://")[1];
        Assert.Equal(Totp.DefaultKeySize, OtpNet.Base32Encoding.ToBytes(encoded).Length);
        Assert.Contains($"otpauth://totp/Behind%20System:admin?secret={encoded}", result.Output);
    }

    [Fact]
    public async Task CommandLineService_GeneratesTotpWithRequestedSize()
    {
        var result = await RunToolsAsync("secret", "generate", "--type", "totp", "--size", "10");

        Assert.Equal(0, result.ExitCode);
        string configurationLine = Assert.Single(result.Output.Split('\n'),
            line => line.StartsWith("To security.json as a secret key value: totp://", StringComparison.Ordinal));
        string encoded = configurationLine.Trim().Split("totp://")[1];
        Assert.Equal(10, OtpNet.Base32Encoding.ToBytes(encoded).Length);
        Assert.Contains($"?secret={encoded}&", result.Output);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(255)]
    public async Task CommandLineService_GeneratesTotpAtSmallAndLargeRequestedSizes(int size)
    {
        var result = await RunToolsAsync("secret", "generate", "--type", "totp", "--size", size.ToString());

        Assert.Equal(0, result.ExitCode);
        string configurationLine = Assert.Single(result.Output.Split('\n'),
            line => line.StartsWith("To security.json as a secret key value: totp://", StringComparison.Ordinal));
        string encoded = configurationLine.Trim().Split("totp://")[1];
        Assert.Equal(size, OtpNet.Base32Encoding.ToBytes(encoded).Length);
        Assert.Contains($"?secret={encoded}&", result.Output);
    }

    [Fact]
    public async Task CommandLineService_GenerateWithUnknownTypeDoesNotGenerateASecret()
    {
        var result = await RunToolsAsync("secret", "generate", "--type", "uuid");

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("To security.json", result.Output);
    }

    [Fact]
    public async Task CommandLineService_GenerateWithoutTypeDoesNotGenerateASecret()
    {
        var result = await RunToolsAsync("secret", "generate");

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("To security.json", result.Output);
        Assert.DoesNotContain("otpauth://", result.Output);
    }

    [Theory]
    [InlineData("TOTP")]
    [InlineData("Totp")]
    [InlineData("")]
    public async Task CommandLineService_GenerateOnlyAcceptsExactTotpType(string type)
    {
        var result = await RunToolsAsync("secret", "generate", "--type", type, "--size", "10");

        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("To security.json", result.Output);
        Assert.DoesNotContain("otpauth://", result.Output);
    }

    [Fact]
    public async Task CommandLineService_ExplicitHelpDoesNotExecuteGenerate()
    {
        var result = await RunToolsAsync("secret", "generate", "--type", "totp", "--help");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("--type", result.Output);
        Assert.DoesNotContain("To security.json", result.Output);
        Assert.DoesNotContain("otpauth://", result.Output);
    }

    [Fact]
    public async Task CommandLineService_PrintsTotpUrisAndRejectsOtherSecretTypes()
    {
        string totp = Totp.Generate().ToConfigurationValue();
        var totpResult = await RunToolsAsync("secret", "uri", "--value", totp, "--account", "test-user");
        var defaultAccountResult = await RunToolsAsync("secret", "uri", "--value", totp);
        var uuidResult = await RunToolsAsync(
            "secret",
            "uri",
            "--value",
            Uuid.CreateVersion7(DateTimeOffset.UtcNow).ToConfigurationValue());
        var invalidTotpResult = await RunToolsAsync("secret", "uri", "--value", "totp://***");

        Assert.Equal(0, totpResult.ExitCode);
        Assert.Contains("test-user", totpResult.Output);
        Assert.Equal(0, defaultAccountResult.ExitCode);
        Assert.Contains("admin", defaultAccountResult.Output);
        Assert.Equal(0, uuidResult.ExitCode);
        Assert.Contains("The value is not a totp secret key.", uuidResult.Output);
        Assert.NotEqual(0, invalidTotpResult.ExitCode);
        Assert.Contains("not a valid Base32 value", invalidTotpResult.Output);
    }

    [Fact]
    public async Task CommandLineService_ReadsUriSecretFromRedirectedInput()
    {
        string secret = Totp.Generate().ToConfigurationValue();

        var result = await RunToolsWithInputAsync(secret + Environment.NewLine, "secret", "uri");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(secret, result.Output);
        Assert.Contains("otpauth://totp/", result.Output);
    }

    [Theory]
    [InlineData("ToTp://JBSWY3DPEHPK3PXP", "otpauth://totp/")]
    [InlineData("UUID://018cc251-f400-7000-8000-000000000000", "The value is not a totp secret key.")]
    public async Task CommandLineService_RedirectedSecretAtEofNeedsNoPrompt(string input, string expected)
    {
        var result = await RunToolsWithInputAsync(input, "secret", "uri");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(expected, result.Output);
        Assert.DoesNotContain("Secret: ", result.Output);
    }

    [Theory]
    [InlineData("uuid://not-a-uuid", "not a valid UUID")]
    [InlineData("invalid", "must be formatted")]
    [InlineData("other://value", "Unsupported secret key type")]
    public async Task CommandLineService_UriReportsInvalidSecrets(string secret, string error)
    {
        var result = await RunToolsAsync("secret", "uri", "--value", secret);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(error, result.Output);
    }

    [Fact]
    public async Task ReadSecret_InteractiveInputHandlesBackspaceAndControlKeys()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        RequireScriptAvailable();

        const string secret = "totp://JBSWY3DPEHPK3PXP";
        var result = await RunInteractiveToolsAsync(
            $"\bx\b\u0001{secret}x\b\r",
            "secret",
            "uri");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(secret, result.Output);
        Assert.Contains("Behind%20System:admin", result.Output);
    }

    [Fact]
    public async Task ReadSecret_InteractiveEnterSubmitsAnEmptyValue()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        RequireScriptAvailable();

        var result = await RunInteractiveToolsAsync("\r", "secret", "uri");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("must be formatted", result.Output);
    }

    [Fact]
    public async Task ReadSecret_InteractiveUuidIsRejectedAsTotp()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        RequireScriptAvailable();

        string uuid = Uuid.CreateVersion7(DateTimeOffset.UtcNow).ToConfigurationValue();
        var result = await RunInteractiveToolsAsync("\b" + uuid + "\u0001\r", "secret", "uri");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("The value is not a totp secret key.", result.Output);
        Assert.DoesNotContain("To security.json as a secret key value:", result.Output);
    }

    [Fact]
    public async Task CommandLineService_UriEscapesAccountAndPreservesSecret()
    {
        string secret = Totp.Generate().ToConfigurationValue();
        string encoded = secret["totp://".Length..];
        var result = await RunToolsAsync("secret", "uri", "--value", secret, "--account", "user + name");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"otpauth://totp/Behind%20System:user%20%2B%20name?secret={encoded}", result.Output);
    }

    [Fact]
    public async Task CommandLineService_ShowsHelpWithoutArgumentsAndReportsParseErrors()
    {
        var help = await RunToolsAsync();
        var invalid = await RunToolsAsync("not-a-command");

        Assert.Equal(0, help.ExitCode);
        Assert.Contains("Behind Core Command Line Tools", help.Output);
        Assert.NotEqual(0, invalid.ExitCode);
        Assert.NotEmpty(invalid.Output);
    }

    [Fact]
    public async Task CommandLineService_ReportsInvalidOptionValue()
    {
        var result = await RunToolsAsync("secret", "generate", "--type", "totp", "--size", "invalid");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("invalid", result.Output);
        Assert.DoesNotContain("To security.json", result.Output);
    }

    [Fact]
    public async Task CommandLineService_ReportsAllParseErrorsWithoutExecutingAction()
    {
        var result = await RunToolsAsync("secret", "generate", "--type", "totp", "--size", "abc", "--bad");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("--bad", result.Output);
        Assert.Contains("abc", result.Output);
        Assert.DoesNotContain("To security.json", result.Output);
        Assert.DoesNotContain("otpauth://", result.Output);
    }

    [Fact]
    public async Task CommandLineService_CreatesStartupConfigurationFromTheStartupCommand()
    {
        string dataDirectory = Path.Combine(_directory, "startup-data");
        string configDirectory = Path.Combine(_directory, "startup-config");
        var result = await RunToolsAsync(
            "startup",
            "create",
            "--data-directory",
            dataDirectory,
            "--config-directory",
            configDirectory,
            "--issuer",
            "test-issuer",
            "--audience",
            "test-audience",
            "--frontend-url",
            "https://example.test/",
            "--email-confirmation");

        Assert.Equal(0, result.ExitCode);
        Assert.True(File.Exists(Path.Combine(configDirectory, "security.json")));
        Assert.True(File.Exists(Path.Combine(configDirectory, "database.json")));
        Assert.True(File.Exists(Path.Combine(dataDirectory, "dataprotection.pfx")));
        Assert.Contains("Authenticator URI of the secret key (admin)", result.Output);
    }

    [Fact]
    public async Task CommandLineService_StartupFlagsControlExistingOwnedFiles()
    {
        string data = Path.Combine(_directory, "data");
        string config = Path.Combine(_directory, "config");
        string security = Path.Combine(config, "security.json");
        string certificate = Path.Combine(data, "dataprotection.pfx");
        string[] command = ["startup", "create", "-d", data, "-c", config];

        var first = await RunToolsAsync(command);
        Assert.Equal(0, first.ExitCode);
        byte[] originalSecurity = File.ReadAllBytes(security);
        byte[] originalCertificate = File.ReadAllBytes(certificate);

        var conflict = await RunToolsAsync(command);
        Assert.NotEqual(0, conflict.ExitCode);
        Assert.Contains(security, conflict.Output);
        Assert.Contains(certificate, conflict.Output);
        Assert.Equal(originalSecurity, File.ReadAllBytes(security));
        Assert.Equal(originalCertificate, File.ReadAllBytes(certificate));

        var skip = await RunToolsAsync([.. command, "-s"]);
        Assert.Equal(0, skip.ExitCode);
        Assert.Contains($"Skipped (already exists): {security}", skip.Output);
        Assert.Equal(originalSecurity, File.ReadAllBytes(security));
        Assert.Equal(originalCertificate, File.ReadAllBytes(certificate));

        var force = await RunToolsAsync([.. command, "-s", "-f"]);
        Assert.Equal(0, force.ExitCode);
        Assert.Contains($"Created: {security}", force.Output);
        Assert.NotEqual(originalSecurity, File.ReadAllBytes(security));
        Assert.NotEqual(originalCertificate, File.ReadAllBytes(certificate));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommandLineService_StartupPartialSecurityCannotBeSkippedButCanBeForced(bool securityExists)
    {
        string data = Path.Combine(_directory, "data");
        string config = Path.Combine(_directory, "config");
        string security = Path.Combine(config, "security.json");
        string certificate = Path.Combine(data, "dataprotection.pfx");
        string existing = securityExists ? security : certificate;
        string missing = securityExists ? certificate : security;
        Directory.CreateDirectory(Path.GetDirectoryName(existing)!);
        File.WriteAllText(existing, "preserved");
        string[] command = ["startup", "create", "--data-directory", data, "--config-directory", config];

        var skip = await RunToolsAsync([.. command, "--skip-existing"]);

        Assert.NotEqual(0, skip.ExitCode);
        Assert.Contains(existing, skip.Output);
        Assert.Equal("preserved", File.ReadAllText(existing));
        Assert.False(File.Exists(missing));
        Assert.False(File.Exists(Path.Combine(config, "database.json")));

        var force = await RunToolsAsync([.. command, "--skip-existing", "--force"]);

        Assert.Equal(0, force.ExitCode);
        Assert.Contains($"Created: {security}", force.Output);
        Assert.DoesNotContain($"Skipped (already exists): {security}", force.Output);
        Assert.NotEqual("preserved", File.ReadAllText(existing));
        Assert.True(File.Exists(missing));
        Assert.True(File.Exists(Path.Combine(config, "database.json")));
    }

    [Fact]
    public async Task CommandLineService_StartupParseErrorDoesNotCreateFiles()
    {
        string data = Path.Combine(_directory, "data");
        string config = Path.Combine(_directory, "config");

        var result = await RunToolsAsync(
            "startup", "create", "--data-directory", data, "--config-directory", config, "--unknown");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("--unknown", result.Output);
        Assert.False(Directory.Exists(data));
        Assert.False(Directory.Exists(config));
    }

    [Fact]
    public async Task CommandLineService_StartupHelpDoesNotCreateFiles()
    {
        string data = Path.Combine(_directory, "data");
        string config = Path.Combine(_directory, "config");

        var result = await RunToolsAsync(
            "startup", "create", "--data-directory", data, "--config-directory", config, "--help");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Generate every configuration file", result.Output);
        Assert.False(Directory.Exists(data));
        Assert.False(Directory.Exists(config));
    }

    [Fact]
    public async Task CommandLineService_CreatesDataProtectionCertificateAndSecurityConfiguration()
    {
        string certificatePath = Path.Combine(_directory, "data", "certificate.pfx");
        string keysPath = Path.Combine(_directory, "data", "keys");
        string outputPath = Path.Combine(_directory, "config", "security.json");
        var result = await RunToolsAsync(
            "dataprotection",
            "create",
            "--certificate",
            certificatePath,
            "--keys-path",
            keysPath,
            "--output",
            outputPath);

        Assert.Equal(0, result.ExitCode);
        Assert.True(File.Exists(certificatePath));
        Assert.True(File.Exists(outputPath));
        Assert.Contains("Certificate:", result.Output);
        Assert.Contains("Security configuration:", result.Output);
    }

    [Fact]
    public void CertificateFile_LoadOrCreateRejectsAnExistingDirectoryAtTheFilePath()
    {
        Directory.CreateDirectory(_directory);
        string certificatePath = Path.Combine(_directory, "certificate.pfx");
        Directory.CreateDirectory(certificatePath);

        Assert.Throws<IOException>(() => certificatePath.LoadOrCreateCertificate("test-password"));
    }

    [Fact]
    public void CertificateFile_DirectCreationCanCreateAndReplaceACertificate()
    {
        Directory.CreateDirectory(_directory);
        string certificatePath = Path.Combine(_directory, "certificate.pfx");

        certificatePath.CreateCertificateFileDirect("test-password", overwrite: false);
        using var first = certificatePath.LoadCertificate("test-password");
        Assert.Throws<IOException>(() => certificatePath.CreateCertificateFileDirect("test-password", overwrite: false));

        certificatePath.CreateCertificateFileDirect("test-password", overwrite: true);
        using var replacement = certificatePath.LoadCertificate("test-password");
        Assert.NotEqual(first.Thumbprint, replacement.Thumbprint);
    }

    [Theory]
    [InlineData("\b\btotp://JBSWY3DPEHPK3PXP")]
    [InlineData("x\btotp://JBSWY3DPEHPK3PXP")]
    [InlineData("xy\b\btotp://JBSWY3DPEHPK3PXP")]
    [InlineData("totp://JBSWY3DPE\u0001HPK3PXP")]
    [InlineData("totp://JBSWY3DPEHPK3PXPx\b")]
    public async Task Focused_ReadSecret_InteractiveEditingPreservesSecret(string input)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        RequireScriptAvailable();

        const string secret = "totp://JBSWY3DPEHPK3PXP";
        var result = await RunInteractiveToolsAsync(input + "\r", "secret", "uri");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains($"To security.json as a secret key value: {secret}", result.Output);
        Assert.Contains("otpauth://totp/Behind%20System:admin", result.Output);
    }

    [Theory]
    [InlineData("totp://JBSWY3DPEHPK3PXP", 0, "otpauth://totp/")]
    [InlineData("uuid://018cc251-f400-7000-8000-000000000000", 0, "The value is not a totp secret key.")]
    [InlineData("totp://***", 1, "not a valid Base32 value")]
    [InlineData("", 1, "must be formatted")]
    public async Task Focused_CommandLineService_UriReadsRedirectedSecret(string secret, int expectedExitCode, string expected)
    {
        var result = await RunToolsWithInputAsync(secret + "\n", "secret", "uri");

        Assert.Equal(expectedExitCode, result.ExitCode);
        Assert.Contains(expected, result.Output);
    }

    [Theory]
    [InlineData("nested/../data.json")]
    [InlineData("./config.json")]
    [InlineData("../sibling.json")]
    public void Focused_StartupPaths_AreAbsoluteAndNormalized(string name)
    {
        var request = FocusedRequest();

        Assert.Equal(Path.GetFullPath(Path.Combine(request.DataDirectory, name)), request.DataPath(name));
        Assert.Equal(Path.GetFullPath(Path.Combine(request.ConfigDirectory, name)), request.ConfigPath(name));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void Focused_StartupRun_RejectsDirectoriesAtOwnedPathsBeforeWriting(
        bool force, bool skip, bool certificate)
    {
        var request = FocusedRequest(force, skip);
        string path = certificate
            ? request.DataPath(StartupSetupRequest.CertificateFileName)
            : request.ConfigPath(StartupSetupRequest.BackendFileName);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "preserved"), "keep");

        var error = Assert.Throws<IOException>(() => request.Run(new StringWriter()));

        Assert.Contains(path, error.Message);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(path, "preserved")));
        Assert.False(File.Exists(request.ConfigPath(StartupSetupRequest.SecurityFileName)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Focused_StartupRun_PartialSecurityOwnershipConflictsWithSkip(bool certificate)
    {
        var request = FocusedRequest(skip: true);
        string path = certificate
            ? request.DataPath(StartupSetupRequest.CertificateFileName)
            : request.ConfigPath(StartupSetupRequest.SecurityFileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "preserved");

        var error = Assert.Throws<IOException>(() => request.Run(new StringWriter()));

        Assert.Contains(path, error.Message);
        Assert.Equal("preserved", File.ReadAllText(path));
        Assert.False(File.Exists(request.ConfigPath(StartupSetupRequest.DatabaseFileName)));
    }

    [Theory]
    [InlineData("backend.json")]
    [InlineData("security.json")]
    public void Focused_StartupRun_RejectsModuleFileConflicts(string file)
    {
        var module = new ModuleDescriptor("example", "Example") { ConfigurationFiles = [file] };
        var request = FocusedRequest() with { Modules = new ModuleCatalog([module]) };

        var error = Assert.Throws<InvalidOperationException>(() => request.Run(new StringWriter()));

        Assert.Contains(file, error.Message);
        Assert.Contains("conflicts", error.Message);
        Assert.False(Directory.Exists(request.ConfigDirectory));
    }

    [Theory]
    [InlineData(StartupArtifactAction.Generate)]
    [InlineData(StartupArtifactAction.Replace)]
    [InlineData(StartupArtifactAction.Skip)]
    public void Focused_StartupStep_ExecutesOnlyTheRequestedAction(StartupArtifactAction action)
    {
        Directory.CreateDirectory(_directory);
        string path = Path.Combine(_directory, "step.json");
        if (action != StartupArtifactAction.Generate)
        {
            File.WriteAllText(path, """{"old":"long content"}""");
        }

        int renders = 0;
        var artifact = new StartupArtifact(path, [path], () =>
        {
            renders++;
            return new StartupRendering("{}", ["rendered message"]);
        });
        using var output = new StringWriter();

        new StartupPlanStep(artifact, action).Execute(output);

        Assert.Equal(action == StartupArtifactAction.Skip ? 0 : 1, renders);
        Assert.Equal(action == StartupArtifactAction.Skip ? """{"old":"long content"}""" : "{}", File.ReadAllText(path));
        Assert.Contains(action == StartupArtifactAction.Skip ? "Skipped" : "Created", output.ToString());
        Assert.Equal(action != StartupArtifactAction.Skip, output.ToString().Contains("rendered message"));
    }

    [Fact]
    public void Focused_StartupRun_SkipPreservesCompleteSecurityAndGeneratesMissingFiles()
    {
        var request = FocusedRequest(skip: true);
        string security = request.ConfigPath(StartupSetupRequest.SecurityFileName);
        string certificate = request.DataPath(StartupSetupRequest.CertificateFileName);
        Directory.CreateDirectory(request.ConfigDirectory);
        Directory.CreateDirectory(request.DataDirectory);
        File.WriteAllText(security, "existing security");
        File.WriteAllText(certificate, "existing certificate");
        using var output = new StringWriter();

        request.Run(output);

        Assert.Equal("existing security", File.ReadAllText(security));
        Assert.Equal("existing certificate", File.ReadAllText(certificate));
        Assert.True(File.Exists(request.ConfigPath(StartupSetupRequest.DatabaseFileName)));
        Assert.Contains($"Skipped (already exists): {security}", output.ToString());
    }

    [Fact]
    public void Focused_StartupRun_ForceReplacesExistingConfigurationEvenWhenSkipIsSet()
    {
        var request = FocusedRequest(force: true, skip: true);
        string backend = request.ConfigPath(StartupSetupRequest.BackendFileName);
        Directory.CreateDirectory(request.ConfigDirectory);
        File.WriteAllText(backend, "old backend");
        using var output = new StringWriter();

        request.Run(output);

        Assert.NotEqual("old backend", File.ReadAllText(backend));
        Assert.Contains($"Created: {backend}", output.ToString());
        Assert.True(File.Exists(request.DataPath(StartupSetupRequest.CertificateFileName)));
    }

    [Fact]
    public async Task ReadSecret_InteractiveTabIsIgnored()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        RequireScriptAvailable();

        var result = await RunInteractiveToolsAsync("totp://JBSW\tY3DPEHPK3PXP\r", "secret", "uri");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("totp://JBSWY3DPEHPK3PXP", result.Output);
    }

    [Fact]
    public async Task ReadSecret_InteractiveBackspaceCanEraseTheWholeValue()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        RequireScriptAvailable();

        var result = await RunInteractiveToolsAsync("abc\b\b\b\r", "secret", "uri");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("must be formatted", result.Output);
    }

    [Fact]
    public async Task ReadSecret_InteractiveInvalidInputIsRejected()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        RequireScriptAvailable();

        var result = await RunInteractiveToolsAsync("private-value\r", "secret", "uri");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("must be formatted", result.Output);
    }

    [Fact]
    public async Task ReadSecret_InteractiveUsesRequestedAccount()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        RequireScriptAvailable();

        var result = await RunInteractiveToolsAsync(
            "totp://JBSWY3DPEHPK3PXP\r", "secret", "uri", "--account", "test user");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Behind%20System:test%20user?", result.Output);
    }

    [Fact]
    public async Task CommandLineService_UriUsesExplicitValueInsteadOfInput()
    {
        const string secret = "totp://JBSWY3DPEHPK3PXP";
        var result = await RunToolsWithInputAsync("invalid\n", "secret", "uri", "--value", secret);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains(secret, result.Output);
        Assert.DoesNotContain("must be formatted", result.Output);
    }

    [Fact]
    public async Task CommandLineService_ExplicitEmptyUriValueDoesNotReadRedirectedSecret()
    {
        var result = await RunToolsWithInputAsync(
            "totp://JBSWY3DPEHPK3PXP\n", "secret", "uri", "--value", "");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("must be formatted", result.Output);
        Assert.DoesNotContain("otpauth://", result.Output);
    }

    [Fact]
    public async Task CommandLineService_UriReadsOnlyTheFirstRedirectedLine()
    {
        var result = await RunToolsWithInputAsync(
            "uuid://018cc251-f400-7000-8000-000000000000\ntotp://JBSWY3DPEHPK3PXP\n", "secret", "uri");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("The value is not a totp secret key.", result.Output);
        Assert.DoesNotContain("otpauth://", result.Output);
    }

    [Fact]
    public async Task CommandLineService_UriAtRedirectedEndOfInputReportsInvalidValue()
    {
        var result = await RunToolsWithInputAsync("", "secret", "uri");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("must be formatted", result.Output);
    }

    [Fact]
    public async Task CommandLineService_UriEscapesUnicodeAccount()
    {
        var result = await RunToolsAsync("secret", "uri", "--value",
            "totp://JBSWY3DPEHPK3PXP", "--account", "árvíz@example.com");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("%C3%A1rv%C3%ADz%40example.com", result.Output);
    }

    [Fact]
    public async Task CommandLineService_UriAcceptsUppercaseUuid()
    {
        var result = await RunToolsAsync("secret", "uri", "--value",
            "uuid://018CC251-F400-7000-8000-000000000000");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("The value is not a totp secret key.", result.Output);
        Assert.DoesNotContain("otpauth://", result.Output);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("65536")]
    public async Task CommandLineService_RejectsSizeOutsideUshortRange(string size)
    {
        var result = await RunToolsAsync("secret", "generate", "--type", "totp", "--size", size);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(size, result.Output);
        Assert.DoesNotContain("To security.json", result.Output);
    }

    [Fact]
    public async Task CommandLineService_RejectsMissingOptionValue()
    {
        var result = await RunToolsAsync("secret", "uri", "--value");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("--value", result.Output);
        Assert.DoesNotContain("otpauth://", result.Output);
    }

    [Fact]
    public async Task CommandLineService_RejectsUnknownOption()
    {
        var result = await RunToolsAsync("secret", "generate", "--unknown");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains("--unknown", result.Output);
        Assert.DoesNotContain("To security.json", result.Output);
    }

    [Fact]
    public async Task CommandLineService_ShortOptionsGenerateAndReadTotp()
    {
        var generated = await RunToolsAsync("secret", "generate", "-t", "totp", "-s", "10");
        string line = Assert.Single(generated.Output.Split('\n'),
            value => value.StartsWith("To security.json as a secret key value: ", StringComparison.Ordinal));
        string secret = line.Trim()["To security.json as a secret key value: ".Length..];

        var uri = await RunToolsAsync("secret", "uri", "-v", secret, "-a", "short options");

        Assert.Equal(0, generated.ExitCode);
        Assert.Equal(10, OtpNet.Base32Encoding.ToBytes(secret["totp://".Length..]).Length);
        Assert.Equal(0, uri.ExitCode);
        Assert.Contains("Behind%20System:short%20options?", uri.Output);
    }

    [Theory]
    [InlineData("\n", "Password cannot be empty.")]
    [InlineData("first\nsecond\n", "Passwords do not match.")]
    [InlineData("", "Password cannot be empty.")]
    public async Task CommandLineService_StartupPromptRejectsInvalidPasswordsWithoutWriting(
        string input, string expected)
    {
        string data = Path.Combine(_directory, "data");
        string config = Path.Combine(_directory, "config");

        var result = await RunToolsWithInputAsync(input, "startup", "create",
            "-d", data, "-c", config, "--prompt");

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(expected, result.Output);
        Assert.False(Directory.Exists(data));
        Assert.False(Directory.Exists(config));
    }

    [Fact]
    public async Task CommandLineService_StartupPromptUsesConfirmedPassword()
    {
        string data = Path.Combine(_directory, "data");
        string config = Path.Combine(_directory, "config");

        var result = await RunToolsWithInputAsync("prompt-password\nprompt-password\n",
            "startup", "create", "-d", data, "-c", config, "-p",
            "--issuer", "custom issuer", "--audience", "custom audience");

        Assert.Equal(0, result.ExitCode);
        using var certificate = Path.Combine(data, "dataprotection.pfx").LoadCertificate("prompt-password");
        Assert.True(certificate.HasPrivateKey);
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(config, "security.json")));
        var security = json.RootElement.GetProperty("Security");
        Assert.Equal("custom issuer", security.GetProperty("Jwt").GetProperty("Issuer").GetString());
        Assert.Equal("custom audience", security.GetProperty("Jwt").GetProperty("Audience").GetString());
    }

    private StartupSetupRequest FocusedRequest(bool force = false, bool skip = false) =>
        new(Path.Combine(_directory, "data"), Path.Combine(_directory, "config"),
            "issuer", "audience", false, "test-password", force, skip);

    private Task<(int ExitCode, string Output)> RunToolsAsync(params string[] arguments) =>
        RunToolsWithInputAsync("", arguments);

    private async Task<(int ExitCode, string Output)> RunToolsWithInputAsync(string input, params string[] arguments)
    {
        Directory.CreateDirectory(_directory);
        var startInfo = new ProcessStartInfo(
            Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = _directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string argument in ToolsArguments(arguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        return await RunProcessAsync(startInfo, input);
    }

    private async Task<(int ExitCode, string Output)> RunInteractiveToolsAsync(
        string input,
        params string[] arguments)
    {
        RequireScriptAvailable();
        Directory.CreateDirectory(_directory);
        string command =
            $"{ShellQuote(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")} {string.Join(" ", ToolsArguments(arguments).Select(ShellQuote))}";
        var startInfo = new ProcessStartInfo("script")
        {
            WorkingDirectory = _directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-q");
        startInfo.ArgumentList.Add("-e");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(command);
        startInfo.ArgumentList.Add("/dev/null");

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the script process.");
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        Task<string>? outputTask = null;
        var prefix = new System.Text.StringBuilder();
        using var deadline = new CancellationTokenSource(ProcessTimeout);
        bool cleanupAttempted = false;
        try
        {
            char[] character = new char[1];
            while (!prefix.ToString().Contains("Secret: ", StringComparison.Ordinal))
            {
                int count = await process.StandardOutput.ReadAsync(character.AsMemory(), deadline.Token);
                if (count == 0)
                {
                    await process.WaitForExitAsync(deadline.Token);
                    throw new InvalidOperationException(
                        $"Secret prompt not found: {prefix} {await errorTask.WaitAsync(deadline.Token)}");
                }

                prefix.Append(character[0]);
            }

            outputTask = process.StandardOutput.ReadToEndAsync();
            await process.StandardInput.WriteAsync(input.AsMemory(), deadline.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(deadline.Token);
            string[] output = await Task.WhenAll(outputTask, errorTask).WaitAsync(deadline.Token);
            return (process.ExitCode, prefix + output[0] + output[1]);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            cleanupAttempted = true;
            using var cleanupDeadline = new CancellationTokenSource(ProcessCleanupTimeout);
            await StopProcessAsync(process, cleanupDeadline.Token);
            string stdout = prefix + (outputTask is null
                ? string.Empty
                : await outputTask.WaitAsync(cleanupDeadline.Token));
            string stderr = await errorTask.WaitAsync(cleanupDeadline.Token);
            throw new TimeoutException($"Interactive process {process.Id} exceeded {ProcessTimeout}. Output: {stdout}{stderr}");
        }
        finally
        {
            if (!process.HasExited && !cleanupAttempted)
            {
                using var cleanupDeadline = new CancellationTokenSource(ProcessCleanupTimeout);
                await StopProcessAsync(process, cleanupDeadline.Token);
            }
        }
    }

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ProcessCleanupTimeout = TimeSpan.FromSeconds(5);
    private static readonly Lazy<bool> ScriptIsAvailable = new(CheckScriptAvailability);

    private static async Task<(int ExitCode, string Output)> RunProcessAsync(
        ProcessStartInfo startInfo,
        string input,
        TimeSpan? timeout = null)
    {
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the process.");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> errorTask = process.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(timeout ?? ProcessTimeout);
        bool cleanupAttempted = false;
        try
        {
            await process.StandardInput.WriteAsync(input.AsMemory(), deadline.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(deadline.Token);
            string[] output = await Task.WhenAll(outputTask, errorTask).WaitAsync(deadline.Token);
            return (process.ExitCode, output[0] + output[1]);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            cleanupAttempted = true;
            using var cleanupDeadline = new CancellationTokenSource(ProcessCleanupTimeout);
            await StopProcessAsync(process, cleanupDeadline.Token);
            string[] output = await Task.WhenAll(outputTask, errorTask).WaitAsync(cleanupDeadline.Token);
            throw new TimeoutException(
                $"Process {process.Id} exceeded {timeout ?? ProcessTimeout}. Output: {output[0]}{output[1]}");
        }
        finally
        {
            if (!process.HasExited && !cleanupAttempted)
            {
                using var cleanupDeadline = new CancellationTokenSource(ProcessCleanupTimeout);
                await StopProcessAsync(process, cleanupDeadline.Token);
            }
        }
    }

    private static async Task StopProcessAsync(Process process, CancellationToken cancellationToken)
    {
        if (!process.HasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        }

        await process.WaitForExitAsync(cancellationToken);
    }

    private static void RequireScriptAvailable()
    {
        if (!ScriptIsAvailable.Value)
        {
            throw new XunitException("Required executable 'script' was not found or could not run its --version check.");
        }
    }

    private static bool CheckScriptAvailability()
    {
        var startInfo = new ProcessStartInfo("script")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--version");

        try
        {
            return RunProcessAsync(startInfo, "", TimeSpan.FromSeconds(5)).GetAwaiter().GetResult().ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    [Fact]
    public async Task ProcessRunner_EnforcesDeadlineAndCapturesOutputBeforeCleanup()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var startInfo = new ProcessStartInfo("sh")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("printf stdout-marker; printf stderr-marker >&2; sleep 30");

        TimeoutException error = await Assert.ThrowsAsync<TimeoutException>(
            () => RunProcessAsync(startInfo, "", TimeSpan.FromSeconds(2)));

        Assert.Contains("stdout-marker", error.Message);
        Assert.Contains("stderr-marker", error.Message);
    }

    private static string ShellQuote(string value) => $"'{value.Replace("'", "'\\''")}'";

    private static string[] ToolsArguments(string[] arguments)
    {
        string assemblyPath = ToolsAssemblyPath();
        string outputDirectory = ToolsProjectOutputDirectory();
        return
        [
            "exec",
            "--runtimeconfig",
            Path.Combine(outputDirectory, "Behind.Core.Tools.runtimeconfig.json"),
            "--depsfile",
            Path.Combine(outputDirectory, "Behind.Core.Tools.deps.json"),
            assemblyPath,
            ..arguments
        ];
    }

    private static string ToolsAssemblyPath()
    {
        string assemblyPath = Path.Combine(AppContext.BaseDirectory, "Behind.Core.Tools.dll");
        if (!File.Exists(assemblyPath))
        {
            throw new InvalidOperationException("Could not locate the instrumented Behind.Core.Tools assembly in the test directory.");
        }

        return assemblyPath;
    }

    private static string ToolsProjectOutputDirectory()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null
               && !File.Exists(Path.Combine(directory.FullName, "src", "Core", "Behind.Core.Tools", "Behind.Core.Tools.csproj")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new InvalidOperationException("Could not locate the Behind.Core.Tools project.");
        }

        string baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        string configuration = new DirectoryInfo(baseDirectory).Parent!.Name;
        string targetFramework = new DirectoryInfo(baseDirectory).Name;
        string outputDirectory = Path.Combine(
            directory.FullName,
            "src",
            "Core",
            "Behind.Core.Tools",
            "bin",
            configuration,
            targetFramework);
        if (!File.Exists(Path.Combine(outputDirectory, "Behind.Core.Tools.runtimeconfig.json")) ||
            !File.Exists(Path.Combine(outputDirectory, "Behind.Core.Tools.deps.json")))
        {
            throw new InvalidOperationException("Could not locate the Behind.Core.Tools runtime configuration and dependencies.");
        }

        return outputDirectory;
    }
}
