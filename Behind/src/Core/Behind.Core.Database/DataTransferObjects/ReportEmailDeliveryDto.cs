using Behind.Common;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record ReportEmailDeliveryDto(
    VersionedKey<Guid> Id,
    Guid ReportId,
    Guid UserId,
    string Email,
    string Body,
    string Status);
