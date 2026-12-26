namespace Behind.Core.Domain;

public sealed record ContentLink(
    string OwnerModuleKey,
    string OwnerResourceKind,
    Guid OwnerResourceId,
    string TargetModuleKey,
    string TargetResourceKind,
    Guid TargetResourceId,
    long TargetVersion = 0);
