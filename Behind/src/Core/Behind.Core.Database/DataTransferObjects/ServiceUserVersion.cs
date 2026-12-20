using Behind.Common;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record ServiceUserVersion
{
    public VersionedKey<Guid> Id { get; init; } = new(Guid.Empty);
    public string Name { get; init; } = string.Empty;
    [Sensible]
    public string ApiKeyHash { get; init; } = string.Empty;
    public bool Enabled { get; init; }

    private ServiceUserVersion()
    {
    }

    public ServiceUserVersion(VersionedKey<Guid> id, string name, string apiKeyHash, bool enabled) =>
        (Id, Name, ApiKeyHash, Enabled) = (id, name, apiKeyHash, enabled);
}
