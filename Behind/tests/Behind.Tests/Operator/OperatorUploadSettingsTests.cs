using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common.Modules;
using Behind.Common.Configuration;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Settings;
using Behind.Operator.Common;
using Behind.Operator.WebApi;
using Behind.Operator.WebApi.Endpoints;
using Behind.Operator.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Behind.Tests.Operator;

public sealed class OperatorUploadSettingsTests : IDisposable
{
    private const string Site = """
        {"Id":"11111111-1111-4111-8111-111111111111","Name":"Incoming",
         "GraphId":"22222222-2222-4222-8222-222222222222","GraphVersion":1,
         "ServiceUserId":"33333333-3333-4333-8333-333333333333","FileInput":"files"}
        """;
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;

    public OperatorUploadSettingsTests()
    {
        File.WriteAllText(Path.Combine(_directory, "operator.json"), """{"OperatorUpload":{"Sites":[]}}""");
    }

    public void Dispose() => Directory.Delete(_directory, true);

    private ConfigurationFileCatalog Catalog => ConfigurationFileCatalog.For(_directory, ["operator.json"], ["operator"]) with
    {
        ModuleConfigurationFields = OperatorModule.Descriptor.ConfigurationFields
    };

    private static IOptions<SecurityConfiguration> Security(bool readOnly = false) =>
        Options.Create(new SecurityConfiguration(readOnly, None, None, None));

    private static SettingsUpdateRequest Request(string path, string value) =>
        new(new Dictionary<string, JsonElement> { [path] = JsonDocument.Parse(value).RootElement.Clone() });

    private Task<Microsoft.AspNetCore.Http.IResult> Update(string path, string value, bool readOnly = false) =>
        SettingsEndpoints.Update("operator.json", Request(path, value), Catalog, TestLocales.Embedded,
            Security(readOnly), NullLogger<SettingsEndpoints>.Instance, CancellationToken.None);

    private async Task<SettingsFileResponse> Listed()
    {
        var result = await SettingsEndpoints.Get(Catalog, TestLocales.Embedded, Security(), CancellationToken.None);
        return Assert.IsType<JsonHttpResult<SettingsResponse>>(result).Value!.Files.Single(file => file.Name == "operator.json");
    }

    [Fact]
    public async Task OtherOperatorSectionsUseDescriptorDefaultsAndValidateTypes()
    {
        var listed = await Listed();
        Assert.Equal(new OperatorBuiltInNodeConfiguration().MaximumTextCharacters.ToString(),
            listed.Fields.Single(field => field.Path == "OperatorExecution:MaximumTextCharacters").Value);
        Assert.Equal(new OperatorScheduleConfiguration().GraphOptionPageSize.ToString(),
            listed.Fields.Single(field => field.Path == "OperatorSchedule:GraphOptionPageSize").Value);
        Assert.Equal(new OperatorReportRetentionConfiguration().MaxGroupsPerSweep.ToString(),
            listed.Fields.Single(field => field.Path == "OperatorReportRetention:MaxGroupsPerSweep").Value);
        Assert.IsType<BadRequest>(await Update("OperatorExecution:MaximumTextCharacters", "\"100\""));
        Assert.IsType<NoContent>(await Update("OperatorExecution:MaximumTextCharacters", "2000000"));
        Assert.Equal("2000000", (await Listed()).Fields.Single(field => field.Path == "OperatorExecution:MaximumTextCharacters").Value);
    }

    [Fact]
    public async Task SiteArrayCanBeAddedReplacedAndCleared()
    {
        var initial = Assert.Single((await Listed()).Fields, field => field.Path == "OperatorUpload:Sites");
        Assert.Equal("array", initial.Type);
        Assert.Equal("[]", initial.Value);

        Assert.IsType<NoContent>(await Update("OperatorUpload:Sites", $"[{Site}]"));
        var listed = await Listed();
        var field = Assert.Single(listed.Fields, item => item.Path == "OperatorUpload:Sites");
        Assert.Single(JsonNode.Parse(field.Value)!.AsArray());
        Assert.DoesNotContain(listed.Fields, item => item.Path.StartsWith("OperatorUpload:Sites:", StringComparison.OrdinalIgnoreCase));
        var configuration = new ConfigurationBuilder().AddJsonFile(Path.Combine(_directory, "operator.json")).Build();
        var settings = configuration.GetSection("OperatorUpload").Get<OperatorUploadConfiguration>()!;
        Assert.True(settings.IsValid());
        Assert.Equal("Incoming", Assert.Single(settings.Sites).Name);

        Assert.IsType<NoContent>(await Update("OperatorUpload:Sites", $"[{Site.Replace("Incoming", "Changed")}]"));
        Assert.Equal("Changed", JsonNode.Parse((await Listed()).Fields.Single(item => item.Path == "OperatorUpload:Sites").Value)![0]!["Name"]!.GetValue<string>());
        Assert.IsType<NoContent>(await Update("OperatorUpload:Sites", "[]"));
        Assert.Empty(JsonNode.Parse((await Listed()).Fields.Single(item => item.Path == "OperatorUpload:Sites").Value)!.AsArray());
    }

    [Fact]
    public async Task SavedSitesReloadForUploadRequests()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _directory });
        builder.AddReloadableJsonFile("operator.json", true);
        builder.Services.AddOptions<OperatorUploadConfiguration>().Bind(builder.Configuration.GetSection("OperatorUpload"));
        using var host = builder.Build();
        var monitor = host.Services.GetRequiredService<IOptionsMonitor<OperatorUploadConfiguration>>();
        Assert.Empty(monitor.CurrentValue.Sites);

        var added = new TaskCompletionSource<OperatorUploadConfiguration>(TaskCreationOptions.RunContinuationsAsynchronously);
        var removed = new TaskCompletionSource<OperatorUploadConfiguration>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = monitor.OnChange(settings =>
        {
            if (settings.Sites.Length == 1)
            {
                added.TrySetResult(settings);
            }
            else if (added.Task.IsCompleted && settings.Sites.Length == 0)
            {
                removed.TrySetResult(settings);
            }
        });
        Assert.IsType<NoContent>(await Update("OperatorUpload:Sites", $"[{Site}]"));
        Assert.Equal("Incoming", Assert.Single((await added.Task.WaitAsync(TimeSpan.FromSeconds(10))).Sites).Name);
        Assert.IsType<NoContent>(await Update("OperatorUpload:Sites", "[]"));
        Assert.Empty((await removed.Task.WaitAsync(TimeSpan.FromSeconds(10))).Sites);
    }

    [Fact]
    public async Task InvalidSitesAndNestedUpdatesAreRejectedWithoutWriting()
    {
        var original = File.ReadAllText(Path.Combine(_directory, "operator.json"));
        foreach (var value in new[]
        {
            "{}", "[null]", "[{}]", $"[{Site},{Site}]",
            $"[{Site.Replace("\"GraphVersion\":1", "\"GraphVersion\":0")}]",
            $"[{Site.Replace("\"FileInput\":\"files\"", "\"FileInput\":\"files\",\"Token\":\"private\"")}]",
            $"[{Site.Replace("\"Name\":\"Incoming\"", "\"Name\":\"Incoming\",\"name\":\"Other\"")}]"
        })
        {
            Assert.IsType<BadRequest>(await Update("OperatorUpload:Sites", value));
            Assert.Equal(original, File.ReadAllText(Path.Combine(_directory, "operator.json")));
        }
        Assert.IsType<BadRequest>(await Update("OperatorUpload:Sites:0:Name", "\"bypass\""));
        Assert.Equal(original, File.ReadAllText(Path.Combine(_directory, "operator.json")));
        Assert.IsType<JsonHttpResult<ConfigurationForbiddenResponse>>(
            await Update("OperatorUpload:Sites", $"[{Site}]", readOnly: true));
        Assert.Equal(original, File.ReadAllText(Path.Combine(_directory, "operator.json")));
    }

    [Theory]
    [InlineData("MaximumFileBytes")]
    [InlineData("MaximumBatchBytes")]
    [InlineData("MaximumFilesPerBatch")]
    [InlineData("MaximumRequestOverheadBytes")]
    [InlineData("MaximumBoundaryCharacters")]
    public async Task UploadLimitsHaveDefaultsAndRequirePositiveIntegers(string name)
    {
        var path = "OperatorUpload:" + name;
        var field = Assert.Single((await Listed()).Fields, item => item.Path == path);
        Assert.Equal("number", field.Type);
        Assert.True(int.Parse(field.Value) > 0);
        var before = File.ReadAllText(Path.Combine(_directory, "operator.json"));
        foreach (var value in new[] { "0", "-1", "1.5", "2147483648", "\"1\"" })
        {
            Assert.IsType<BadRequest>(await Update(path, value));
            Assert.Equal(before, File.ReadAllText(Path.Combine(_directory, "operator.json")));
        }
        Assert.IsType<NoContent>(await Update(path, "4096"));
        Assert.Equal(4096, JsonNode.Parse(File.ReadAllText(Path.Combine(_directory, "operator.json")))!["OperatorUpload"]![name]!.GetValue<int>());
    }

    [Fact]
    public async Task InvalidExistingArrayNeverLeaksNestedSecrets()
    {
        File.WriteAllText(Path.Combine(_directory, "operator.json"),
            """{"OperatorUpload":{"Sites":[{"Password":"private-password"}]}}""");
        var response = await Listed();
        Assert.DoesNotContain("private-password", JsonSerializer.Serialize(response));
        Assert.DoesNotContain(response.Fields, field => field.Path == "OperatorUpload:Sites");
        Assert.Contains(response.Fields, field => field.Path.EndsWith(":Password", StringComparison.Ordinal) && field.Sensitive);
    }

    [Fact]
    public void ModuleArrayMustBelongToAnOwnedConfigurationFile()
    {
        var descriptor = new ModuleDescriptor("sample", "Sample")
        {
            ConfigurationFiles = ["sample.json"],
            ConfigurationFields = [new ModuleConfigurationField("other.json", "Sample:Items",
                JsonSerializer.SerializeToElement(Array.Empty<string>()), _ => true)]
        };
        Assert.False(ModuleCatalog.Create([descriptor]).IsValid);
    }

    [Fact]
    public void ModuleSettingsRejectSensitiveValuesEvenWithPermissiveValidators()
    {
        var field = new ModuleConfigurationField("sample.json", "Sample:Items",
            JsonSerializer.SerializeToElement(Array.Empty<object>()), _ => true);
        Assert.False(field.Accepts(JsonDocument.Parse("""[{"nested":{"Password":"secret"}}]""").RootElement));
        Assert.True(field.Accepts(JsonDocument.Parse("""[{"nested":{"Name":"visible"}}]""").RootElement));
        Assert.False((field with { Path = "Sample:ApiKey" }).Accepts(JsonSerializer.SerializeToElement("value")));
        var descriptor = new ModuleDescriptor("sample", "Sample")
        {
            ConfigurationFiles = ["sample.json"],
            ConfigurationFields = [field with { DefaultValue = JsonDocument.Parse("""[{"Token":"secret"}]""").RootElement.Clone() }]
        };
        Assert.False(ModuleCatalog.Create([descriptor]).IsValid);
    }

    [Fact]
    public void InvalidReloadedConfigurationReturnsServiceUnavailable()
    {
        var options = Substitute.For<IOptionsSnapshot<OperatorUploadConfiguration>>();
        options.Value.Returns(_ => throw new OptionsValidationException(
            nameof(OperatorUploadConfiguration), typeof(OperatorUploadConfiguration), ["Invalid upload settings."]));
        var result = OperatorUploadEndpoints.List(new DefaultHttpContext(), options,
            NullLogger<OperatorExecutionEngine>.Instance);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<StatusCodeHttpResult>(result).StatusCode);
    }
}
