using System.Text.Json;

namespace Behind.Operator.WebApi;

public sealed record OperatorUploadConfiguration
{
    private static readonly JsonSerializerOptions SiteJsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly HashSet<string> SiteProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(OperatorUploadSite.Id), nameof(OperatorUploadSite.Name), nameof(OperatorUploadSite.GraphId),
        nameof(OperatorUploadSite.GraphVersion), nameof(OperatorUploadSite.ServiceUserId), nameof(OperatorUploadSite.FileInput)
    };

    public int MaximumFileBytes { get; init; } = 10_485_760;
    public int MaximumBatchBytes { get; init; } = 52_428_800;
    public int MaximumFilesPerBatch { get; init; } = 100;
    public int MaximumRequestOverheadBytes { get; init; } = 1_048_576;
    public int MaximumBoundaryCharacters { get; init; } = 128;
    public OperatorUploadSite[] Sites { get; init; } = [];

    public bool IsValid() =>
        MaximumFileBytes > 0 && MaximumBatchBytes > 0 && MaximumFilesPerBatch > 0 && MaximumRequestOverheadBytes > 0
        && MaximumBoundaryCharacters > 0
        && Sites is not null
        && Sites.All(site => site is not null && site.Id != Guid.Empty && !string.IsNullOrWhiteSpace(site.Name)
            && site.GraphId != Guid.Empty && site.GraphVersion > 0 && site.ServiceUserId != Guid.Empty
            && !string.IsNullOrWhiteSpace(site.FileInput))
        && Sites.Select(site => site.Id).Distinct().Count() == Sites.Length;

    public static bool IsValidSites(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (var site in value.EnumerateArray())
        {
            if (site.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in site.EnumerateObject())
            {
                if (!SiteProperties.Contains(property.Name) || !names.Add(property.Name))
                {
                    return false;
                }
            }
        }
        try
        {
            var sites = value.Deserialize<OperatorUploadSite[]>(SiteJsonOptions);
            return sites is not null && new OperatorUploadConfiguration { Sites = sites }.IsValid();
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed record OperatorUploadSite
{
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public Guid GraphId { get; init; }
    public long GraphVersion { get; init; }
    public Guid ServiceUserId { get; init; }
    public string FileInput { get; init; } = "";
}
