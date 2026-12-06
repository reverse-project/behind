using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Behind.Common;
using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.Zip.Compression;
using LzmaNet;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Common;

public static class OperatorArchiveNodeExecutors
{
    public static ImmutableArray<IOperatorNodeExecutor> CreateAll(OperatorBuiltInNodeConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        ImmutableArray<IOperatorNodeExecutor> executors =
        [
            new ArchiveExecutor("zip", false, configuration),
            new ArchiveExecutor("zip", true, configuration),
            new ArchiveExecutor("tar", false, configuration),
            new ArchiveExecutor("tar", true, configuration),
            new ArchiveExecutor("gzip", false, configuration),
            new ArchiveExecutor("gzip", true, configuration),
            new ArchiveExecutor("tar-gz", false, configuration),
            new ArchiveExecutor("tar-gz", true, configuration),
            new ArchiveExecutor("xz", false, configuration),
            new ArchiveExecutor("xz", true, configuration),
            new ArchiveExecutor("tar-xz", false, configuration),
            new ArchiveExecutor("tar-xz", true, configuration),
            new ArchiveEntryExecutor(configuration),
            new AppendArchiveEntryExecutor(configuration)
        ];
        return executors.AddRange(executors.Select(executor => new ExecutionStageNodeExecutor(executor)));
    }
}

internal sealed class ArchiveExecutor(string format, bool decompress, OperatorBuiltInNodeConfiguration configuration)
    : BuiltInExecutor(
        $"operator.transform.{(decompress ? "decompress" : "compress")}-{format}",
        $"operator.transform.{(decompress ? "decompress" : "compress")}-{format}",
        OperatorNodeKind.Transformer, OperatorStage.DataCollection,
        [Input("value", decompress || format is "gzip" or "xz" ? OperatorDataType.Text : OperatorDataType.List)],
        !decompress || format is "gzip" or "xz" ? OperatorDataType.Text : OperatorDataType.List,
        configuration, OperatorRetrySafety.Idempotent)
{
    private long ByteLimit => Configuration.MaximumTextCharacters / 4L * 3;

    public override async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (decompress)
            {
                var input = Decode(Text(execution, "value").Value);
                if (format is "gzip" or "tar-gz")
                {
                    input = Gunzip(input, cancellationToken);
                }
                else if (format is "xz" or "tar-xz")
                {
                    input = await Unxz(input, cancellationToken);
                }
                if (format is "gzip" or "xz")
                {
                    return Output(Encode(input));
                }
                return Output(await ReadArchive(input, cancellationToken));
            }

            byte[] data;
            if (format is "gzip" or "xz")
            {
                data = Decode(Text(execution, "value").Value);
            }
            else
            {
                data = await WriteArchive((OperatorList)Value(execution, "value", OperatorDataType.List), cancellationToken);
            }
            if (format is "gzip" or "tar-gz")
            {
                data = await Gzip(data, cancellationToken);
            }
            else if (format is "xz" or "tar-xz")
            {
                data = await Xz(data, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Output(Encode(data));
        }
        catch (LzmaMemoryLimitException)
        {
            throw Error("operator.resource.limit", "Archive data exceeds the configured size limit.");
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or FormatException
            or ArgumentException or NotSupportedException or OverflowException or LzmaException or SharpZipBaseException)
        {
            throw Error("operator.archive.invalid", "The archive or its input is invalid or unsupported.");
        }
    }

    private byte[] Decode(string value)
    {
        CheckTextLength(value, "base64 input");
        var bytes = Convert.FromBase64String(value);
        CheckBytes(bytes.LongLength);
        return bytes;
    }

    private OperatorText Encode(byte[] value)
    {
        CheckBytes(value.LongLength);
        var encoded = Convert.ToBase64String(value);
        CheckTextLength(encoded, "base64 output");
        return new OperatorText(encoded);
    }

    private void CheckBytes(long count)
    {
        if (count > ByteLimit)
        {
            throw Error("operator.resource.limit", "Archive data exceeds the configured size limit.");
        }
    }

    internal static void ValidateName(string name, HashSet<string> names)
    {
        if (string.IsNullOrEmpty(name) || name.StartsWith('/') || name.Contains('\\') || name.Contains(':')
            || name.Any(char.IsControl) || name.Split('/').Any(part => part is "" or "." or "..")
            || !names.Add(name))
        {
            throw Error("operator.archive.name", "An archive entry name is invalid or duplicated.");
        }
        try
        {
            _ = new UTF8Encoding(false, true).GetByteCount(name);
        }
        catch (EncoderFallbackException)
        {
            throw Error("operator.archive.name", "An archive entry name is invalid or duplicated.");
        }
    }

    internal static (OperatorText Name, OperatorText Data) ReadEntry(OperatorValue item)
    {
        if (item is not OperatorObject entry || entry.Values.Count != 2
            || !entry.Values.TryGetValue("name", out var nameValue) || nameValue is not OperatorText name
            || !entry.Values.TryGetValue("data", out var dataValue) || dataValue is not OperatorText data)
        {
            throw Error("operator.input.invalid", "Archive entries must contain text name and base64 data.");
        }
        return (name, data);
    }

    private async Task<byte[]> WriteArchive(OperatorList list, CancellationToken cancellationToken)
    {
        if (list.Values.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "The archive exceeds the configured entry limit.");
        }
        using var output = new ArchiveBoundedStream(ByteLimit, cancellationToken);
        using var zip = format == "zip" ? new ZipArchive(output, ZipArchiveMode.Create, true) : null;
        using var tar = format != "zip" ? new TarWriter(output, TarEntryFormat.Pax, true) : null;
        var validator = new ArchiveEntryValidator(Configuration, cancellationToken);
        foreach (var item in list.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (name, data) = ReadEntry(item);
            var bytes = validator.Add(name, data);
            if (zip is not null)
            {
                var zipEntry = zip.CreateEntry(name.Value);
                using var destination = zipEntry.Open();
                await destination.WriteAsync(bytes, cancellationToken);
            }
            else
            {
                using var source = new MemoryStream(bytes, false);
                var tarEntry = new PaxTarEntry(TarEntryType.RegularFile, name.Value) { DataStream = source };
                await tar!.WriteEntryAsync(tarEntry, cancellationToken);
            }
        }
        zip?.Dispose();
        tar?.Dispose();
        if (tar is not null && output.Length == 0)
        {
            await output.WriteAsync(new byte[1024], cancellationToken);
        }
        return output.ToArray();
    }

    private async Task<OperatorList> ReadArchive(byte[] bytes, CancellationToken cancellationToken)
    {
        using var input = new MemoryStream(bytes, false);
        var entries = ImmutableArray.CreateBuilder<OperatorValue>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        long textTotal = 0;

        async Task Add(string name, Stream content, long length, uint? crc)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entries.Count >= Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "The archive exceeds the configured entry limit.");
            }
            CheckTextLength(name, "entry name");
            ValidateName(name, names);
            if (length < 0 || length > ByteLimit - total)
            {
                throw Error("operator.resource.limit", "Archive data exceeds the configured size limit.");
            }
            using var output = new ArchiveBoundedStream(ByteLimit - total, cancellationToken);
            await content.CopyToAsync(output, cancellationToken);
            var data = output.ToArray();
            if (data.LongLength != length || crc.HasValue && Crc32(data, cancellationToken) != crc.Value)
            {
                throw Error("operator.archive.invalid", "The archive is invalid or incomplete.");
            }
            total += data.Length;
            var encoded = Encode(data);
            textTotal += (long)name.Length + encoded.Value.Length;
            if (textTotal > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "Archive entries exceed the configured character limit.");
            }
            entries.Add(new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("name", new OperatorText(name)).Add("data", encoded)));
        }

        if (format == "zip")
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            if (zip.Entries.Count > Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "The archive exceeds the configured entry limit.");
            }
            foreach (var entry in zip.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var kind = (entry.ExternalAttributes >> 16) & 0xF000;
                if (kind != 0 && kind != 0x8000)
                {
                    throw Error("operator.archive.invalid", "Only regular files are supported.");
                }
                using var content = entry.Open();
                await Add(entry.FullName, content, entry.Length, entry.Crc32);
            }
        }
        else
        {
            if (bytes.Length < 1024 || bytes.Length % 512 != 0
                || bytes.AsSpan(bytes.Length - 1024).IndexOfAnyExcept((byte)0) >= 0)
            {
                throw Error("operator.archive.invalid", "The archive is invalid or incomplete.");
            }
            using var tar = new TarReader(input);
            TarEntry? entry;
            while ((entry = await tar.GetNextEntryAsync(false, cancellationToken)) is not null)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                {
                    throw Error("operator.archive.invalid", "Only regular files are supported.");
                }
                if (entry.DataStream is null && entry.Length != 0)
                {
                    throw Error("operator.archive.invalid", "The archive is invalid or incomplete.");
                }
                await Add(entry.Name, entry.DataStream ?? Stream.Null, entry.Length, null);
            }
            if (bytes.AsSpan((int)input.Position).IndexOfAnyExcept((byte)0) >= 0)
            {
                throw Error("operator.archive.invalid", "The archive is invalid or incomplete.");
            }
        }
        return new OperatorList(entries.ToImmutable());
    }

    private async Task<byte[]> Gzip(byte[] bytes, CancellationToken cancellationToken)
    {
        using var output = new ArchiveBoundedStream(ByteLimit, cancellationToken);
        using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
        {
            await gzip.WriteAsync(bytes, cancellationToken);
        }
        return output.ToArray();
    }

    private byte[] Gunzip(byte[] bytes, CancellationToken cancellationToken)
    {
        if (bytes.Length == 0)
        {
            throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
        }
        using var output = new ArchiveBoundedStream(ByteLimit, cancellationToken);
        var buffer = new byte[8192];
        var inflater = new Inflater(true);
        var offset = 0;
        while (offset < bytes.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            offset = GzipHeader(bytes, offset, cancellationToken);
            var start = (int)output.Length;
            inflater.Reset();
            inflater.SetInput(bytes, offset, bytes.Length - offset);
            while (!inflater.IsFinished)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var count = inflater.Inflate(buffer);
                if (count == 0 && !inflater.IsFinished)
                {
                    throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
                }
                output.Write(buffer, 0, count);
            }
            offset = checked(offset + (int)inflater.TotalIn);
            if (bytes.Length - offset < 8
                || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)) !=
                    Crc32(output.GetBuffer().AsSpan(start, (int)output.Length - start), cancellationToken)
                || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 4)) != (uint)inflater.TotalOut)
            {
                throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
            }
            ValidateGzipDeflate(bytes, offset - (int)inflater.TotalIn, (int)inflater.TotalIn,
                output, start, buffer, cancellationToken);
            offset += 8;
        }
        return output.ToArray();
    }

    private static void ValidateGzipDeflate(byte[] bytes, int offset, int length, ArchiveBoundedStream output,
        int outputStart, byte[] buffer, CancellationToken cancellationToken)
    {
        using var input = new MemoryStream(bytes, offset, length, false);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        var position = outputStart;
        int count;
        while ((count = deflate.Read(buffer)) != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count > output.Length - position
                || !buffer.AsSpan(0, count).SequenceEqual(output.GetBuffer().AsSpan(position, count)))
            {
                throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
            }
            position += count;
        }
        if (position != output.Length)
        {
            throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
        }
    }

    private static int GzipHeader(byte[] bytes, int offset, CancellationToken cancellationToken)
    {
        var start = offset;
        if (bytes.Length - offset < 10 || bytes[offset] != 0x1f || bytes[offset + 1] != 0x8b
            || bytes[offset + 2] != 8 || (bytes[offset + 3] & 0xe0) != 0)
        {
            throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
        }
        var flags = bytes[offset + 3];
        offset += 10;
        if ((flags & 4) != 0)
        {
            if (bytes.Length - offset < 2)
            {
                throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
            }
            var length = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
            offset += 2;
            if (bytes.Length - offset < length)
            {
                throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
            }
            offset += length;
        }
        if ((flags & 8) != 0)
        {
            offset = GzipTerminatedField(bytes, offset, cancellationToken);
        }
        if ((flags & 16) != 0)
        {
            offset = GzipTerminatedField(bytes, offset, cancellationToken);
        }
        if ((flags & 2) != 0)
        {
            if (bytes.Length - offset < 2 || BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset))
                != unchecked((ushort)Crc32(bytes.AsSpan(start, offset - start), cancellationToken)))
            {
                throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
            }
            offset += 2;
        }
        return offset;
    }

    private static int GzipTerminatedField(byte[] bytes, int offset, CancellationToken cancellationToken)
    {
        while (offset < bytes.Length)
        {
            if ((offset & 8191) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            if (bytes[offset++] == 0)
            {
                return offset;
            }
        }
        throw Error("operator.archive.invalid", "The gzip stream is invalid or incomplete.");
    }

    private async Task<byte[]> Xz(byte[] bytes, CancellationToken cancellationToken)
    {
        using var output = new ArchiveBoundedStream(ByteLimit, cancellationToken);
        var options = new XzCompressOptions
        {
            Preset = Configuration.XzCompressionPreset,
            Threads = 1,
            CheckType = XzCheckType.Crc32
        };
        await using (var xz = new XzCompressStream(output, options, true))
        {
            await xz.WriteAsync(bytes, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return output.ToArray();
    }

    private async Task<byte[]> Unxz(byte[] bytes, CancellationToken cancellationToken)
    {
        using var input = new MemoryStream(bytes, false);
        using var xz = new XzDecompressStream(input, new XzDecompressOptions
        {
            Threads = 1,
            MaxOutputSize = ByteLimit
        });
        using var output = new ArchiveBoundedStream(ByteLimit, cancellationToken);
        await xz.CopyToAsync(output, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return output.ToArray();
    }

    private static uint Crc32(ReadOnlySpan<byte> data, CancellationToken cancellationToken)
    {
        var crc = uint.MaxValue;
        for (var index = 0; index < data.Length; index++)
        {
            if ((index & 8191) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            crc ^= data[index];
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
            }
        }
        return ~crc;
    }
}

internal sealed class ArchiveEntryExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.select-archive-entry", "operator.transform.select-archive-entry",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.List), Input("name", OperatorDataType.Text)],
    OperatorDataType.Text, configuration, OperatorRetrySafety.Idempotent)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = (OperatorList)Value(execution, "value", OperatorDataType.List);
        var requested = Text(execution, "name").Value;
        CheckTextLength(requested, "entry name");
        ArchiveExecutor.ValidateName(requested, new HashSet<string>(StringComparer.Ordinal));
        if (entries.Values.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "The archive exceeds the configured entry limit.");
        }

        var validator = new ArchiveEntryValidator(Configuration, cancellationToken);
        Option<OperatorText> selected = None;
        foreach (var item in entries.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (name, data) = ArchiveExecutor.ReadEntry(item);
            _ = validator.Add(name, data);
            if (string.Equals(name.Value, requested, StringComparison.Ordinal))
            {
                selected = Some(data);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return selected.Match(
            () => throw Error("operator.archive.entry.missing", "The requested archive entry is unavailable."),
            value => ValueTask.FromResult(Output(value)));
    }
}

internal sealed class AppendArchiveEntryExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.append-archive-entry", "operator.transform.append-archive-entry",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.List, false), Input("name", OperatorDataType.Text), Input("data", OperatorDataType.Text)],
    OperatorDataType.List, configuration, OperatorRetrySafety.Idempotent)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = execution.Inputs.ContainsKey("value")
            ? (OperatorList)Value(execution, "value", OperatorDataType.List)
            : new OperatorList([]);
        if (entries.Values.Length >= Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "The archive exceeds the configured entry limit.");
        }

        var name = Text(execution, "name");
        var data = Text(execution, "data");
        var validator = new ArchiveEntryValidator(Configuration, cancellationToken);
        foreach (var item in entries.Values)
        {
            var (entryName, entryData) = ArchiveExecutor.ReadEntry(item);
            _ = validator.Add(entryName, entryData);
        }
        _ = validator.Add(name, data);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("name", name).Add("data", data));
        return ValueTask.FromResult(Output(new OperatorList(entries.Values.Add(entry))));
    }
}

internal sealed class ArchiveEntryValidator(OperatorBuiltInNodeConfiguration configuration, CancellationToken cancellationToken)
{
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private int _count;
    private long _characters;
    private long _bytes;

    public byte[] Add(OperatorText name, OperatorText data)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (++_count > configuration.MaximumListItems)
        {
            throw new OperatorExecutionException("operator.resource.limit", "The archive exceeds the configured entry limit.");
        }
        if (name.Value.Length > configuration.MaximumTextCharacters)
        {
            throw new OperatorExecutionException("operator.resource.limit", "The entry name exceeds the configured character limit.");
        }
        ArchiveExecutor.ValidateName(name.Value, _names);
        _characters += (long)name.Value.Length + data.Value.Length;
        if (_characters > configuration.MaximumTextCharacters)
        {
            throw new OperatorExecutionException("operator.resource.limit", "Archive entries exceed the configured character limit.");
        }
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(data.Value);
        }
        catch (FormatException)
        {
            throw new OperatorExecutionException("operator.archive.invalid", "The archive or its input is invalid or unsupported.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        _bytes += bytes.Length;
        if (_bytes > configuration.MaximumTextCharacters / 4L * 3)
        {
            throw new OperatorExecutionException("operator.resource.limit", "Archive data exceeds the configured size limit.");
        }
        return bytes;
    }
}

internal sealed class ArchiveBoundedStream(long limit, CancellationToken cancellationToken) : MemoryStream
{
    private void Check(int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (count > limit - Position)
        {
            throw new OperatorExecutionException("operator.resource.limit", "Archive data exceeds the configured size limit.");
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        Check(count);
        base.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Check(buffer.Length);
        base.Write(buffer);
    }

    public override void WriteByte(byte value)
    {
        Check(1);
        base.WriteByte(value);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Check(buffer.Length);
        return base.WriteAsync(buffer, cancellationToken);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Check(count);
        return base.WriteAsync(buffer, offset, count, cancellationToken);
    }
}
