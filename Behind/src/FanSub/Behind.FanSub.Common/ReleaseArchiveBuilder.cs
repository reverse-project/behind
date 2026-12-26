using System.IO.Compression;

namespace Behind.FanSub.Common;

public sealed record ReleaseArchiveInputPage(Guid Id, string FileName, byte[] Content);

public sealed record ReleaseArchiveManifestPage(Guid Id, string FileName);

public sealed record ReleaseArchiveManifest(
    Guid WorkUnitId,
    Guid ReleaseId,
    long ReleaseVersion,
    string Locale,
    IReadOnlyList<ReleaseArchiveManifestPage> Pages);

public abstract record ReleaseArchiveBuildResult
{
    public sealed record Built(byte[] Bytes, ReleaseArchiveManifest Manifest) : ReleaseArchiveBuildResult;

    public sealed record InvalidInput : ReleaseArchiveBuildResult;

    public sealed record TooLarge : ReleaseArchiveBuildResult;
}

public static class ReleaseArchiveBuilder
{
    private static readonly DateTimeOffset ZipEpoch =
        new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static ReleaseArchiveBuildResult Build(
        Guid workUnitId,
        Guid releaseId,
        long releaseVersion,
        string locale,
        IReadOnlyList<ReleaseArchiveInputPage> pages,
        long maximumBytes)
    {
        if (workUnitId == Guid.Empty
            || releaseId == Guid.Empty
            || releaseVersion < 1
            || string.IsNullOrWhiteSpace(locale)
            || pages is null
            || pages.Count == 0
            || maximumBytes <= 0)
        {
            return new ReleaseArchiveBuildResult.InvalidInput();
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            if (page is null
                || page.Content is null
                || page.Id == Guid.Empty
                || page.Content.Length == 0
                || !IsSafeFileName(page.FileName)
                || !names.Add(page.FileName))
            {
                return new ReleaseArchiveBuildResult.InvalidInput();
            }
        }

        using var output = new BoundedMemoryStream(maximumBytes);
        try
        {
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var page in pages)
                {
                    var entry = archive.CreateEntry(page.FileName, CompressionLevel.Optimal);
                    entry.LastWriteTime = ZipEpoch;
                    using var entryContent = entry.Open();
                    entryContent.Write(page.Content);
                }
            }
        }
        catch (ArchiveSizeExceededException)
        {
            return new ReleaseArchiveBuildResult.TooLarge();
        }

        return new ReleaseArchiveBuildResult.Built(
            output.ToArray(),
            new ReleaseArchiveManifest(
                workUnitId,
                releaseId,
                releaseVersion,
                locale,
                pages.Select(page => new ReleaseArchiveManifestPage(page.Id, page.FileName)).ToArray()));
    }

    private static bool IsSafeFileName(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
        && fileName == fileName.Trim()
        && !fileName.EndsWith(".", StringComparison.Ordinal)
        && fileName is not ("." or "..")
        && !fileName.Any(character =>
            char.IsControl(character) || character is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
        && !IsReservedWindowsFileName(fileName);

    private static bool IsReservedWindowsFileName(string fileName)
    {
        var stem = fileName.Split('.')[0];
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
               || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
               || stem.Length == 4
               && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                   || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
               && stem[3] is >= '1' and <= '9';
    }

    private sealed class BoundedMemoryStream(long maximumBytes) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureWriteFits(count);
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureWriteFits(buffer.Length);
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            EnsureWriteFits(1);
            base.WriteByte(value);
        }

        public override void SetLength(long value)
        {
            if (value > maximumBytes)
            {
                throw new ArchiveSizeExceededException();
            }
            base.SetLength(value);
        }

        private void EnsureWriteFits(int count)
        {
            if (count < 0 || Position > maximumBytes - count)
            {
                throw new ArchiveSizeExceededException();
            }
        }
    }

    private sealed class ArchiveSizeExceededException : Exception
    {
    }
}
