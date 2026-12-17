using Behind.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;

namespace Behind.Common.Configuration;

public sealed class ResilientJsonConfigurationSource : JsonConfigurationSource
{
    public Option<Action<string, Exception>> OnReloadFailed { get; init; }

    public override IConfigurationProvider Build(IConfigurationBuilder builder)
    {
        EnsureDefaults(builder);

        return new ResilientJsonConfigurationProvider(this);
    }
}

public sealed class ResilientJsonConfigurationProvider(ResilientJsonConfigurationSource source)
    : JsonConfigurationProvider(source)
{
    private int _loaded;

    public bool IsFor(FileInfo file)
    {
        var path = source.FileProvider?.GetFileInfo(source.Path ?? string.Empty).PhysicalPath;
        return path is not null && string.Equals(Path.GetFullPath(path), file.FullName,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    public override void Load(Stream stream)
    {
        try
        {
            base.Load(stream);
            Volatile.Write(ref _loaded, 1);
        }
        catch (Exception exception) when (Volatile.Read(ref _loaded) == 1)
        {
            source.OnReloadFailed.Match(
                () => { },
                callback => callback(source.Path ?? string.Empty, exception));
        }
    }
}
