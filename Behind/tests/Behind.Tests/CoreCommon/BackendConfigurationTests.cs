using Behind.Common.Storage;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Tests.CoreCommon;

public class BackendConfigurationTests
{
    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    [Fact]
    public void SectionName_IsBackend()
    {
        Assert.Equal("Backend", BackendConfiguration.SectionName);
    }

    [Fact]
    public void VfsRoot_IsTheVfsFolderOfTheDataDirectory()
    {
        var configuration = new BackendConfiguration { DataDirectory = "/srv/data" };

        Assert.Equal(Path.Combine("/srv/data", "vfs"), configuration.VfsRoot);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void VfsRoot_WithoutADataDirectory_Throws(string? directory)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => new BackendConfiguration { DataDirectory = directory }.VfsRoot);

        Assert.Contains("Backend:DataDirectory", exception.Message);
    }

    [Fact]
    public async Task AddVfsContentStore_RegistersAStoreRootedInTheConfiguredDataDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"behind-backend-{Guid.NewGuid():N}");

        try
        {
            using var provider = new ServiceCollection()
                .AddVfsContentStore(Configuration(new() { ["Backend:DataDirectory"] = directory }))
                .BuildServiceProvider();

            await provider.GetRequiredService<IContentStore>().Write("a/file", [1]);

            Assert.True(File.Exists(Path.Combine(directory, "vfs", "a", "file")));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void AddVfsContentStore_WithoutADataDirectory_FailsAtRegistration()
    {
        Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddVfsContentStore(Configuration(new())));
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, true)]
    [InlineData(0, 1, false)]
    [InlineData(-1, 1, false)]
    [InlineData(2, 1, false)]
    [InlineData(1, 0, false)]
    public void NotificationPageSizesRequirePositiveSizeWithinMaximum(int size, int max, bool expected)
    {
        Assert.Equal(expected, NotificationsConfiguration.IsValidPageSize(size, max));
        Assert.Equal(expected, new NotificationsConfiguration { PageSize = size, MaxPageSize = max }.HasValidPageSize);
    }

    [Fact]
    public void NotificationValidationChecksPollingAndEveryWebPushLimit()
    {
        var defaults = new NotificationsConfiguration();
        Assert.True(defaults.IsValid);
        Assert.True((defaults with { Enabled = false, WebPush = defaults.WebPush with { Enabled = false } }).IsValid);
        var invalid = new[]
        {
            defaults with { PollIntervalSeconds = 0 },
            defaults with { PageSize = 0 },
            defaults with { MaxPageSize = 0 },
            defaults with { WebPush = defaults.WebPush with { EndpointMaxLength = 0 } },
            defaults with { WebPush = defaults.WebPush with { DeliveryTimeoutSeconds = -1 } },
            defaults with { WebPush = defaults.WebPush with { BatchSize = 0 } },
            defaults with { WebPush = defaults.WebPush with { SubscriptionBatchSize = 0 } },
            defaults with { WebPush = defaults.WebPush with { MaxAttempts = 0 } },
            defaults with { WebPush = defaults.WebPush with { RetryDelaySeconds = 0 } }
        };
        Assert.All(invalid, value => Assert.False(value.IsValid));
        Assert.True((defaults with
        {
            PollIntervalSeconds = 1, PageSize = 1, MaxPageSize = 1,
            WebPush = defaults.WebPush with
            {
                EndpointMaxLength = 1, DeliveryTimeoutSeconds = 1, BatchSize = 1,
                SubscriptionBatchSize = 1, MaxAttempts = 1, RetryDelaySeconds = 1
            }
        }).IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void SchedulerInvalidLimitsUseDefaultsAndDisableTimeout(int invalid)
    {
        var scheduler = new SchedulerConfiguration
        {
            TickSeconds = invalid, MaxConcurrentRuns = invalid, RunTimeoutMinutes = invalid,
            MaxCatchUpMinutes = -1, PreviewCount = invalid, MaxPreviewCount = invalid,
            ParticipantSearchLimit = invalid, MaxSessionCleanupAgeDays = invalid
        };
        Assert.Equal(TimeSpan.FromSeconds(SchedulerConfiguration.DefaultTickSeconds), scheduler.TickInterval);
        Assert.Equal(SchedulerConfiguration.DefaultMaxConcurrentRuns, scheduler.ConcurrencyLimit);
        Assert.Equal(None, scheduler.RunTimeout);
        Assert.Equal(SchedulerConfiguration.DefaultMaxCatchUpMinutes, scheduler.CatchUpMinutes);
        Assert.Equal(SchedulerConfiguration.DefaultMaxPreviewCount, scheduler.PreviewLimit);
        Assert.Equal(SchedulerConfiguration.DefaultPreviewCount, scheduler.DefaultPreview);
        Assert.Equal(SchedulerConfiguration.DefaultParticipantSearchLimit, scheduler.ParticipantLimit);
        Assert.Equal(SchedulerConfiguration.DefaultMaxSessionCleanupAgeDays, scheduler.SessionCleanupAgeLimit);
    }

    [Fact]
    public void SchedulerUsesPositiveValuesAndClampsPreviewToLimit()
    {
        var scheduler = new SchedulerConfiguration
        {
            TickSeconds = 2, MaxConcurrentRuns = 3, RunTimeoutMinutes = 4,
            MaxCatchUpMinutes = 0, PreviewCount = 8, MaxPreviewCount = 2,
            ParticipantSearchLimit = 6, MaxSessionCleanupAgeDays = 7
        };
        Assert.Equal(TimeSpan.FromSeconds(2), scheduler.TickInterval);
        Assert.Equal(3, scheduler.ConcurrencyLimit);
        Assert.Equal(TimeSpan.FromMinutes(4), scheduler.RunTimeout.Match(() => throw new InvalidOperationException(), value => value));
        Assert.Equal(0, scheduler.CatchUpMinutes);
        Assert.Equal(2, scheduler.PreviewLimit);
        Assert.Equal(2, scheduler.DefaultPreview);
        Assert.Equal(2, (scheduler with { PreviewCount = 0 }).DefaultPreview);
        Assert.Equal(1, (scheduler with { PreviewCount = 1 }).DefaultPreview);
        Assert.Equal(6, scheduler.ParticipantLimit);
        Assert.Equal(7, scheduler.SessionCleanupAgeLimit);
    }
}
