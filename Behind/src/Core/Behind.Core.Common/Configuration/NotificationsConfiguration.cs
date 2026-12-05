using Behind.Common;

namespace Behind.Core.Common.Configuration;

public sealed record NotificationsConfiguration
{
    public const string SectionName = "Backend:Notifications";

    public bool Enabled { get; init; } = true;
    public int PollIntervalSeconds { get; init; } = 60;
    public int PageSize { get; init; } = 20;
    public int MaxPageSize { get; init; } = 100;
    public WebPushConfiguration WebPush { get; init; } = new();
}

public sealed record WebPushConfiguration
{
    public bool Enabled { get; init; }
    public string Subject { get; init; } = "";
    public string PublicKey { get; init; } = "";
    [Sensible]
    public string PrivateKey { get; init; } = "";
    public string[] AllowedHosts { get; init; } =
    [
        "fcm.googleapis.com",
        "updates.push.services.mozilla.com",
        "*.push.apple.com",
        "web.push.apple.com",
        "wns.windows.com",
        "*.notify.windows.com"
    ];
    public int EndpointMaxLength { get; init; } = 2048;
    public int DeliveryTimeoutSeconds { get; init; } = 15;
    public int BatchSize { get; init; } = 100;
    public int SubscriptionBatchSize { get; init; } = 100;
    public int MaxAttempts { get; init; } = 3;
    public int RetryDelaySeconds { get; init; } = 60;
}
