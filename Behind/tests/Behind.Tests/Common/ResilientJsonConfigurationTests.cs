using Behind.Common.Configuration;
using Behind.Common.Logging;
using Behind.Tests.Helpers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Text;

namespace Behind.Tests.Common;

public sealed class ResilientJsonConfigurationTests : IDisposable
{
    private readonly string _directory = Directory.CreateDirectory(
        Path.Combine(Directory.GetCurrentDirectory(), $"configuration-test-{Guid.NewGuid():N}")).FullName;

    public void Dispose() => Directory.Delete(_directory, true);

    private string Write(string name, string json)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, json);

        return path;
    }

    private HostApplicationBuilder BuilderFor(string path, bool optional = false)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _directory });
        builder.AddReloadableJsonFile(path, optional);

        return builder;
    }

    [Fact]
    public async Task AddReloadableJsonFile_PicksUpChangesOfTheFile()
    {
        var path = Write("app.json", """{ "Section": { "Value": "one" } }""");
        var builder = BuilderFor(path);

        void Update() => File.WriteAllText(path, """{ "Section": { "Value": "two" } }""");

        Update();

        Assert.Equal("two", await Wait.UntilAsync(() => builder.Configuration["Section:Value"], value => value == "two", Update));
    }

    [Fact]
    public async Task AddReloadableJsonFile_OptionalFileCreatedLater_IsPickedUp()
    {
        var path = Path.Combine(_directory, "later.json");
        var builder = BuilderFor(path, optional: true);

        void Create() => File.WriteAllText(path, """{ "Section": { "Value": "created" } }""");

        Create();

        Assert.Equal("created", await Wait.UntilAsync(() => builder.Configuration["Section:Value"], value => value == "created", Create));
    }

    [Fact]
    public void AddReloadableJsonFile_OptionalMissingFileLeavesConfigurationUsable()
    {
        var builder = BuilderFor(Path.Combine(_directory, "missing.json"), optional: true);

        Assert.Null(builder.Configuration["Section:Value"]);
    }

    [Fact]
    public void AddReloadableJsonFile_RequiredMissingFileThrows()
    {
        var path = Path.Combine(_directory, "missing.json");

        Assert.Throws<FileNotFoundException>(() => BuilderFor(path));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task AddReloadableJsonFile_InvalidJsonAfterTheFirstLoad_KeepsTheLastGoodValuesAndReportsTheFailure()
    {
        var path = Write("app.json", """{ "Section": { "Value": "good" } }""");
        var builder = BuilderFor(path);
        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var shared = (ConfigurationReloadFailures)builder.Services
            .Single(d => d.ServiceType == typeof(ConfigurationReloadFailures)).ImplementationInstance!;
        shared.Failed += (source, _) => failures.Enqueue(source);

        void Break() => File.WriteAllText(path, "{ not json");

        Break();
        await Wait.UntilAsync(() => failures.Count, count => count > 0, Break);

        Assert.Equal("good", builder.Configuration["Section:Value"]);
        Assert.Equal(Path.GetFileName(path), failures.First());
    }

    [Fact]
    public async Task AddReloadableJsonFile_FixedFileAfterInvalidJson_LoadsAgain()
    {
        var path = Write("app.json", """{ "Section": { "Value": "good" } }""");
        var builder = BuilderFor(path);

        void Fix() => File.WriteAllText(path, """{ "Section": { "Value": "fixed" } }""");

        File.WriteAllText(path, "{ not json");
        await Task.Delay(500);
        Fix();

        Assert.Equal("fixed", await Wait.UntilAsync(() => builder.Configuration["Section:Value"], value => value == "fixed", Fix));
    }

    [Fact]
    public void AddReloadableJsonFile_InvalidJsonOnTheFirstLoad_Throws()
    {
        var path = Write("app.json", "{ not json");

        Assert.ThrowsAny<Exception>(() => BuilderFor(path));
    }

    [Fact]
    public void AddReloadableJsonFile_AfterAddSerilog_KeepsTheStreamBasedDefaultsWorking()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _directory });
        builder.AddSerilog();

        builder.AddReloadableJsonFile(Write("app.json", """{ "Section": { "Value": "one" } }"""), false);

        Assert.Equal("one", builder.Configuration["Section:Value"]);
        Assert.Equal("Information", builder.Configuration["Serilog:MinimumLevel:Default"]);
    }

    [Fact]
    public void AddReloadableJsonFile_RegistersTheFailureLoggerOnce()
    {
        var builder = BuilderFor(Write("one.json", "{}"));
        builder.AddReloadableJsonFile(Write("two.json", "{}"), false);

        Assert.Single(builder.Services, d => d.ImplementationType == typeof(ConfigurationReloadFailureLogger));
        Assert.Single(builder.Services, d => d.ServiceType == typeof(ConfigurationReloadFailures));
    }

    [Fact]
    public void Provider_IgnoresMalformedReloadWhenNoFailureCallbackIsConfigured()
    {
        var source = new ResilientJsonConfigurationSource { Path = "app.json" };
        var provider = (ResilientJsonConfigurationProvider)source.Build(new ConfigurationBuilder());

        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("""{"Section":{"Value":"good"}}""")));
        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("{ not json")));

        Assert.True(provider.TryGet("Section:Value", out var value));
        Assert.Equal("good", value);
    }

    [Fact]
    public void Provider_UnsupportedJsonRootOnReloadKeepsLastGoodValuesAndReportsFailure()
    {
        string? failurePath = null;
        Exception? failure = null;
        var source = new ResilientJsonConfigurationSource
        {
            Path = "app.json",
            OnReloadFailed = Some<Action<string, Exception>>((path, exception) =>
            {
                failurePath = path;
                failure = exception;
            })
        };
        var provider = (ResilientJsonConfigurationProvider)source.Build(new ConfigurationBuilder());
        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("""{"value":"good"}""")));

        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("null")));

        Assert.Equal("app.json", failurePath);
        Assert.IsType<FormatException>(failure);
        Assert.True(provider.TryGet("value", out var value));
        Assert.Equal("good", value);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    public void Provider_UnsupportedRootOnInitialLoadThrowsWithoutReportingReload(string json)
    {
        var failures = new List<Exception>();
        var source = new ResilientJsonConfigurationSource
        {
            OnReloadFailed = Some<Action<string, Exception>>((_, exception) => failures.Add(exception))
        };
        var provider = new ResilientJsonConfigurationProvider(source);

        Assert.Throws<FormatException>(() => provider.Load(new MemoryStream(Encoding.UTF8.GetBytes(json))));
        Assert.Empty(failures);
    }

    [Fact]
    public void Provider_ValidReloadReplacesOldValuesIncludingNullValues()
    {
        var provider = new ResilientJsonConfigurationProvider(new ResilientJsonConfigurationSource());
        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("""{"old":"value","retained":"before"}""")));

        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("""{"retained":null,"new":"after"}""")));

        Assert.False(provider.TryGet("old", out _));
        Assert.True(provider.TryGet("retained", out var retained));
        Assert.Null(retained);
        Assert.True(provider.TryGet("new", out var added));
        Assert.Equal("after", added);
    }

    [Fact]
    public void Provider_IsFor_MatchesItsResolvedFileAndRejectsOtherFiles()
    {
        var path = Write("app.json", "{}");
        var builder = BuilderFor(path);
        var provider = Assert.Single(((IConfigurationRoot)builder.Configuration).Providers
            .OfType<ResilientJsonConfigurationProvider>());

        Assert.True(provider.IsFor(new FileInfo(path)));
        Assert.False(provider.IsFor(new FileInfo(Path.Combine(_directory, "other.json"))));
    }

    [Fact]
    public void Provider_IsForWithoutConfiguredPath_ReturnsFalse()
    {
        var source = new ResilientJsonConfigurationSource { Path = null! };
        var provider = (ResilientJsonConfigurationProvider)source.Build(new ConfigurationBuilder());

        Assert.False(provider.IsFor(new FileInfo(Path.Combine(_directory, "app.json"))));
    }

    [Fact]
    public void Provider_WithoutFileProviderOrPath_ReportsFailedReloadAndKeepsValues()
    {
        string? failurePath = null;
        Exception? failure = null;
        var source = new ResilientJsonConfigurationSource
        {
            OnReloadFailed = Some<Action<string, Exception>>((path, exception) =>
            {
                failurePath = path;
                failure = exception;
            })
        };
        var provider = new ResilientJsonConfigurationProvider(source);

        Assert.False(provider.IsFor(new FileInfo(Path.Combine(_directory, "app.json"))));
        Assert.Throws<FormatException>(() => provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("{"))));
        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("""{"value":"good"}""")));
        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("{")));

        Assert.Equal("", failurePath);
        Assert.NotNull(failure);
        Assert.True(provider.TryGet("value", out var value));
        Assert.Equal("good", value);
    }

    [Fact]
    public void Provider_FailedInitialLoadThenSuccessfulLoadRecoversAndReportsLaterFailures()
    {
        var failures = new List<string>();
        var source = new ResilientJsonConfigurationSource
        {
            Path = "app.json",
            OnReloadFailed = Some<Action<string, Exception>>((path, _) => failures.Add(path))
        };
        var provider = new ResilientJsonConfigurationProvider(source);

        Assert.Throws<FormatException>(() => provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("{"))));
        Assert.Empty(failures);
        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("""{"value":"first"}""")));
        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("{")));
        Assert.True(provider.TryGet("value", out var retained));
        Assert.Equal("first", retained);
        provider.Load(new MemoryStream(Encoding.UTF8.GetBytes("""{"value":"second"}""")));
        Assert.True(provider.TryGet("value", out var recovered));
        Assert.Equal("second", recovered);
        Assert.Equal(["app.json"], failures);
    }

    [Fact]
    public async Task ConfigurationReloadFailureLogger_LogsReportedFailures()
    {
        var failures = new ConfigurationReloadFailures();
        var logger = new CapturingLogger<ConfigurationReloadFailureLogger>();
        var service = new ConfigurationReloadFailureLogger(failures, logger);

        await service.StartAsync(CancellationToken.None);
        failures.Report("email.json", new InvalidOperationException("bad"));
        await service.StopAsync(CancellationToken.None);
        failures.Report("email.json", new InvalidOperationException("ignored"));

        Assert.Equal(1, logger.Entries.Count(entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Error));
    }

    [Fact]
    public async Task OptionsCacheInvalidationService_ClearsTheTargetCacheWhenTheSourceChanges()
    {
        var configuration = new ReloadableMemoryConfiguration(new Dictionary<string, string?> { ["Sample:Name"] = "first" });
        using var source = new ReloadableOption<string>(configuration, c => c["Sample:Name"]!);
        var cache = new OptionsCache<object>();
        cache.GetOrAdd("name", () => new object());
        var service = new OptionsCacheInvalidationService<string, object>(source, cache);

        await service.StartAsync(CancellationToken.None);
        configuration.Update("Sample:Name", "second");
        await service.StopAsync(CancellationToken.None);

        Assert.True(cache.TryAdd("name", new object()));
    }

    [Fact]
    public async Task OptionsCacheInvalidationService_StopsObservingChangesAfterStop()
    {
        var configuration = new ReloadableMemoryConfiguration(new Dictionary<string, string?> { ["Sample:Name"] = "first" });
        using var source = new ReloadableOption<string>(configuration, c => c["Sample:Name"]!);
        var cache = new OptionsCache<object>();
        var cached = cache.GetOrAdd("name", () => new object());
        var service = new OptionsCacheInvalidationService<string, object>(source, cache);

        await service.StopAsync(CancellationToken.None);
        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);
        configuration.Update("Sample:Name", "second");

        Assert.Same(cached, cache.GetOrAdd("name", () => new object()));
    }
}
