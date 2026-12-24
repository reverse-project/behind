namespace Behind.FanSub.Domain;

public sealed record WorkRelationship(WorkRelationshipKind Kind)
{
    public const string EntityType = nameof(WorkRelationship);
}
