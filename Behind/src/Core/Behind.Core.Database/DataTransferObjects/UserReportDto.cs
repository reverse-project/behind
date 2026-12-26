using Behind.Common;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record UserReportDto(
    VersionedKey<Guid> Id,
    Guid ReporterId,
    Guid ConversationId,
    string TargetIds,
    string Reason,
    string SourceType,
    Guid SourceId,
    Guid? SourceAuthorId,
    string EvidenceContent,
    string Status,
    Guid? ResolvedById,
    string Resolution,
    string ReporterMessage,
    string ReportedEmail)
{
    public IReadOnlyList<Guid> Users => TargetIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(Guid.Parse).ToArray();
}
