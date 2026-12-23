namespace Behind.Core.Database.Aggregates;

public sealed class EntityLifecycleState(string entityName, string entityKey, long generation)
{
    public string EntityName { get; private set; } = entityName;

    public string EntityKey { get; private set; } = entityKey;

    public long Generation { get; private set; } = generation;

    public void Advance() => Generation = checked(Generation + 1);
}
