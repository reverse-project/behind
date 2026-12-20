using Behind.Common;

namespace Behind.Core.Domain;

public sealed record UserReport(
    [property: Sensible] string Reason,
    string SourceType,
    [property: Sensible] string EvidenceContent,
    string Status,
    string Resolution,
    [property: Sensible] string ReporterMessage,
    [property: Sensible] string ReportedEmail)
{
    public const int MaxReasonLength = 10_000;
    public const int MaxEvidenceLength = 100_000;
    public const int MaxTargets = 20;
}

public sealed record ReportEmailDelivery(
    [property: Sensible] string Email,
    [property: Sensible] string Body,
    string Status);
