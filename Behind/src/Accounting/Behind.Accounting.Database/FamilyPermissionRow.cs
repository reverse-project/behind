using Behind.Accounting.Domain;
using Behind.Common;

namespace Behind.Accounting.Database;

public sealed record FamilyPermissionRow(
    [property: Sensible] Guid FamilySpaceId,
    [property: Sensible] Guid UserId,
    [property: Sensible] FamilyPermissions Permissions);
