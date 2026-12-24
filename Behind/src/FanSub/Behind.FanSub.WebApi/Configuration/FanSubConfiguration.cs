using Behind.Common;

namespace Behind.FanSub.WebApi.Configuration;

public sealed record FanSubConfiguration
{
    public const string SectionName = "FanSub";
    public const long MaxRequestBytes = 128L * 1024 * 1024;
    public const long MaxReleaseImportExpandedBytesLimit = 256L * 1024 * 1024;
    public const int MaxReleaseImportPagesLimit = 1000;
    public const long MaxDecodedPagePixelsLimit = 100_000_000;
    public const long MaxReleaseArchiveBytesLimit = 128L * 1024 * 1024;
    public const long DefaultMaxPageImageBytes = 10L * 1024 * 1024;
    public const long DefaultMaxReleaseArchiveBytes = 128L * 1024 * 1024;
    public const long DefaultMaxReleaseImportBytes = 64L * 1024 * 1024;
    public const long DefaultMaxReleaseImportExpandedBytes = 128L * 1024 * 1024;
    public const int DefaultMaxReleaseImportPages = 500;
    public const long DefaultMaxDecodedPagePixels = ImageThumbnailExtensions.MaxPixels;

    public long MaxPageImageBytes { get; init; } = DefaultMaxPageImageBytes;

    public long MaxReleaseArchiveBytes { get; init; } = DefaultMaxReleaseArchiveBytes;

    public long MaxReleaseImportBytes { get; init; } = DefaultMaxReleaseImportBytes;

    public long MaxReleaseImportExpandedBytes { get; init; } = DefaultMaxReleaseImportExpandedBytes;

    public int MaxReleaseImportPages { get; init; } = DefaultMaxReleaseImportPages;

    public long MaxDecodedPagePixels { get; init; } = DefaultMaxDecodedPagePixels;
}
