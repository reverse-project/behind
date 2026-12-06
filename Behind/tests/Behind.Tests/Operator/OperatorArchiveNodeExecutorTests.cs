using System.Collections.Immutable;
using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Domain;
using ICSharpCode.SharpZipLib.Checksum;
using Microsoft.Extensions.Logging.Abstractions;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorArchiveNodeExecutorTests
{
    [Theory]
    [InlineData("zip")]
    [InlineData("tar")]
    [InlineData("gzip")]
    [InlineData("tar-gz")]
    [InlineData("xz")]
    [InlineData("tar-xz")]
    public async Task CompressionUtilitiesRoundTripBothInputTypes(string format)
    {
        var binary = format is "gzip" or "xz";
        var input = binary ? (OperatorValue)Base64([1, 2, 3]) : Entries(("a", [1, 2, 3]));
        var compressed = await ExecuteNode("operator.transform.compression", Inputs(
            ("format", new OperatorText(format)), (binary ? "value" : "entries", input)));
        var decompressed = await ExecuteNode("operator.transform.decompression.execution", Inputs(
            ("format", new OperatorText(format)), ("value", compressed["result"])));
        if (binary)
        {
            Assert.Equal(input, decompressed["result"]);
        }
        else
        {
            var entry = Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(decompressed["entries"]).Values));
            Assert.Equal(new OperatorText("a"), entry.Values["name"]);
            Assert.Equal(Base64([1, 2, 3]), entry.Values["data"]);
        }
    }

    [Fact]
    public async Task CompressionUtilityRejectsConflictingInputsAndUnknownFormats()
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode("operator.transform.compression",
            Inputs(("format", new OperatorText("zip")), ("value", Base64([1])), ("entries", Entries()))));
        Assert.Equal("operator.input.invalid", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode("operator.transform.decompression",
            Inputs(("format", new OperatorText("unknown")), ("value", Base64([1])))));
        Assert.Equal("operator.input.invalid", error.Code);
    }

    [Theory]
    [InlineData("json", "{\"a\":1}", "{\"a\":1}")]
    [InlineData("xml", "<root><child>value</child></root>", "<root><child>value</child></root>")]
    public async Task DocumentUtilitiesSelectFunctionsAndTypedOutputs(string format, string input, string minified)
    {
        var key = $"operator.transform.{format}";
        var args = Inputs(("value", new OperatorText(input)), ("function", new OperatorText("minify")));
        Assert.Equal(new OperatorText(minified), (await ExecuteNode(key, args))["result"]);
        Assert.Contains('\n', Assert.IsType<OperatorText>((await ExecuteNode(key,
            args.SetItem("function", new OperatorText("beautify"))))["result"]).Value);
        Assert.Equal(new OperatorBoolean(true), (await ExecuteNode(key + ".execution",
            args.SetItem("function", new OperatorText("validate"))))["valid"]);
        Assert.IsType<OperatorObject>((await ExecuteNode(key, args.SetItem("function", new OperatorText("parse"))))["object"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            ExecuteNode(key, args.SetItem("function", new OperatorText("validate-schema"))));
        Assert.Equal("operator.input.missing", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            ExecuteNode(key, args.SetItem("function", new OperatorText("unknown"))));
        Assert.Equal("operator.input.invalid", error.Code);
    }

    [Fact]
    public async Task DocumentUtilitiesPassSchemasAndDtdToValidators()
    {
        var json = await ExecuteNode("operator.transform.json", Inputs(
            ("value", new OperatorText("1")), ("function", new OperatorText("validate-schema")),
            ("schema", new OperatorText("""{"type":"string"}"""))));
        Assert.Equal(new OperatorBoolean(false), json["valid"]);
        var xml = await ExecuteNode("operator.transform.xml", Inputs(
            ("value", new OperatorText("<root/>")), ("function", new OperatorText("validate-standalone-dtd")),
            ("dtd", new OperatorText("<!ELEMENT root EMPTY>"))));
        Assert.Equal(new OperatorBoolean(true), xml["valid"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".execution")]
    public async Task UtilityNodesConnectThroughExecutionEngine(string suffix)
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll();
        var document = executors.Single(item => item.Capability.Reference.Key == "operator.transform.json" + suffix);
        var compression = executors.Single(item => item.Capability.Reference.Key == "operator.transform.compression" + suffix);
        var decompression = executors.Single(item => item.Capability.Reference.Key == "operator.transform.decompression" + suffix);
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var compressedId = Guid.NewGuid();
        var decompressedId = Guid.NewGuid();
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Utilities",
        [
            new OperatorNode(firstId, "Minify", document.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                .Add("value", new OperatorLiteralInput(new OperatorText("{ \"a\": 1 }")))
                .Add("function", new OperatorLiteralInput(new OperatorText("minify"))), None),
            new OperatorNode(secondId, "Parse", document.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                .Add("value", new OperatorOutputInput(firstId, "result"))
                .Add("function", new OperatorLiteralInput(new OperatorText("parse"))), None),
            new OperatorNode(compressedId, "Compress", compression.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                .Add("entries", new OperatorLiteralInput(Entries(("a", [1, 2, 3]))))
                .Add("format", new OperatorLiteralInput(new OperatorText("zip"))), None),
            new OperatorNode(decompressedId, "Decompress", decompression.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                .Add("value", new OperatorOutputInput(compressedId, "result"))
                .Add("format", new OperatorLiteralInput(new OperatorText("zip"))), None)
        ], [], [], [], OperatorErrorPolicy.Stop, None);
        var engine = new OperatorExecutionEngine(executors, new AllowExecution(), NullLogger<OperatorExecutionEngine>.Instance);
        var result = await engine.ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, [],
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "utility", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Console);
        var run = result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value.Root.Run);
        Assert.True(run.Status == OperatorRunStatus.Succeeded,
            run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        Assert.IsType<OperatorObject>(Assert.Single(run.Outcomes, item => item.NodeId == secondId).Outputs["object"]);
        Assert.IsType<OperatorList>(Assert.Single(run.Outcomes, item => item.NodeId == decompressedId).Outputs["entries"]);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar")]
    [InlineData("tar-gz")]
    [InlineData("tar-xz")]
    public async Task RoundTripsNamedBinaryEntries(string format)
    {
        var input = Entries(("folder/file.bin", new byte[] { 0, 255, 13, 10 }), ("empty", []));
        var archive = (await Execute(format, false, input))["result"];
        var result = Assert.IsType<OperatorList>((await Execute(format, true, archive))["result"]);
        Assert.Equal(input.Values.Length, result.Values.Length);
        for (var index = 0; index < result.Values.Length; index++)
        {
            var expected = Assert.IsType<OperatorObject>(input.Values[index]);
            var actual = Assert.IsType<OperatorObject>(result.Values[index]);
            Assert.Equal(expected.Values["name"], actual.Values["name"]);
            Assert.Equal(expected.Values["data"], actual.Values["data"]);
        }
        Assert.IsType<OperatorList>((await Execute(format, true, archive, executionStage: true))["result"]);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar")]
    [InlineData("tar-gz")]
    [InlineData("tar-xz")]
    public async Task BuildsAndCompressesArchiveEntryLists(string format)
    {
        var first = await ExecuteNode("operator.transform.append-archive-entry", Inputs(
            ("name", new OperatorText("folder/a.bin")), ("data", Base64([0, 255]))));
        var second = await ExecuteNode("operator.transform.append-archive-entry.execution", Inputs(
            ("value", first["result"]), ("name", new OperatorText("empty")), ("data", new OperatorText(""))));
        Assert.Single(Assert.IsType<OperatorList>(first["result"]).Values);
        var archive = (await Execute(format, false, second["result"]))["result"];
        var entries = (await Execute(format, true, archive))["result"];
        Assert.Equal(Base64([0, 255]), (await ExecuteNode("operator.transform.select-archive-entry",
            Inputs(("value", entries), ("name", new OperatorText("folder/a.bin")))))["result"]);
        Assert.Equal(new OperatorText(""), (await ExecuteNode("operator.transform.select-archive-entry",
            Inputs(("value", entries), ("name", new OperatorText("empty")))))["result"]);
    }

    [Fact]
    public async Task AppendingArchiveEntriesRejectsInvalidInputsAndEnforcesLimits()
    {
        const string key = "operator.transform.append-archive-entry";
        var input = Inputs(("name", new OperatorText("a")), ("data", new OperatorText("AQI=")));
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            input.SetItem("value", Entries(("a", [])))));
        Assert.Equal("operator.archive.name", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            input.SetItem("name", new OperatorText("../a"))));
        Assert.Equal("operator.archive.name", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            input.SetItem("data", new OperatorText("!"))));
        Assert.Equal("operator.archive.invalid", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            input.SetItem("value", new OperatorList([new OperatorText("bad")]))));
        Assert.Equal("operator.input.invalid", error.Code);
        var invalidEntry = new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("name", new OperatorText("b")).Add("data", new OperatorText("!")));
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            input.SetItem("value", new OperatorList([invalidEntry]))));
        Assert.Equal("operator.archive.invalid", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            input.SetItem("value", new OperatorText("bad"))));
        Assert.Equal("operator.input.invalid", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            input.SetItem("value", Entries(("b", []))), Configuration(1)));
        Assert.Equal("operator.resource.limit", error.Code);

        var settings = Configuration() with { MaximumTextCharacters = 5000, MaximumTemplateOutputCharacters = 5000 };
        var data = new OperatorText(new string('A', 4996));
        Assert.Single(Assert.IsType<OperatorList>((await ExecuteNode(key,
            Inputs(("name", new OperatorText("file")), ("data", data)), settings))["result"]).Values);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            Inputs(("name", new OperatorText("files")), ("data", data)), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExecuteNode(key, input, cancellationToken: cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuildsArchiveFromGraphOutputs(bool executionStage)
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll();
        var suffix = executionStage ? ".execution" : "";
        var convert = executors.Single(item => item.Capability.Reference.Key == "operator.transform.convert" + suffix);
        var append = executors.Single(item => item.Capability.Reference.Key == "operator.transform.append-archive-entry" + suffix);
        var compress = executors.Single(item => item.Capability.Reference.Key == "operator.transform.compress-zip" + suffix);
        var convertId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var compressId = Guid.NewGuid();
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Build archive",
            [
                new OperatorNode(convertId, "Encode", convert.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("value", new OperatorLiteralInput(new OperatorText("hello")))
                    .Add("format", new OperatorLiteralInput(new OperatorText("base64")))
                    .Add("direction", new OperatorLiteralInput(new OperatorText("encode"))), None),
                new OperatorNode(firstId, "First", append.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("name", new OperatorLiteralInput(new OperatorText("hello.txt")))
                    .Add("data", new OperatorOutputInput(convertId, "result")), None),
                new OperatorNode(secondId, "Second", append.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("value", new OperatorOutputInput(firstId, "result"))
                    .Add("name", new OperatorLiteralInput(new OperatorText("binary")))
                    .Add("data", new OperatorLiteralInput(Base64([0, 255]))), None),
                new OperatorNode(compressId, "Compress", compress.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("value", new OperatorOutputInput(secondId, "result")), None)
            ], [], [], [], OperatorErrorPolicy.Stop, None);
        var engine = new OperatorExecutionEngine(executors, new AllowExecution(), NullLogger<OperatorExecutionEngine>.Instance);
        var result = await engine.ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, [],
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "archive", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Console);
        var run = result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value.Root.Run);
        Assert.True(run.Status == OperatorRunStatus.Succeeded,
            run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        var archive = Assert.Single(run.Outcomes, item => item.NodeId == compressId).Outputs["result"];
        var entries = (await Execute("zip", true, archive))["result"];
        Assert.Equal(Base64(Encoding.UTF8.GetBytes("hello")), (await ExecuteNode("operator.transform.select-archive-entry",
            Inputs(("value", entries), ("name", new OperatorText("hello.txt")))))["result"]);
        Assert.Equal(Base64([0, 255]), (await ExecuteNode("operator.transform.select-archive-entry",
            Inputs(("value", entries), ("name", new OperatorText("binary")))))["result"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectsNamedArchiveEntryForCsvParsing(bool executionStage)
    {
        var source = Entries(("other.bin", [0xff]), ("folder/data.csv", Encoding.UTF8.GetBytes("name,score\nAda,42")));
        var archive = (await Execute("zip", false, source))["result"];
        var entries = (await Execute("zip", true, archive, executionStage: executionStage))["result"];
        var suffix = executionStage ? ".execution" : "";
        var selected = await ExecuteNode("operator.transform.select-archive-entry" + suffix,
            Inputs(("value", entries), ("name", new OperatorText("folder/data.csv"))));
        var decoded = await ExecuteNode("operator.transform.convert" + suffix, Inputs(
            ("value", selected["result"]), ("format", new OperatorText("base64")),
            ("direction", new OperatorText("decode"))));
        var parsed = await ExecuteNode("operator.transform.parse-csv" + suffix, Inputs(
            ("value", decoded["result"]), ("header", new OperatorBoolean(true))));
        var row = Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(parsed["result"]).Values));
        Assert.Equal(new OperatorText("Ada"), row.Values["name"]);
        Assert.Equal(new OperatorText("42"), row.Values["score"]);
    }

    [Fact]
    public async Task ArchiveEntrySelectionRejectsInvalidOrAmbiguousInputs()
    {
        async Task<OperatorExecutionException> Error(OperatorValue entries, string name) =>
            await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(
                "operator.transform.select-archive-entry", Inputs(("value", entries), ("name", new OperatorText(name)))));

        Assert.Equal("operator.archive.entry.missing", (await Error(Entries(("File", [])), "file")).Code);
        Assert.Equal("operator.archive.entry.missing", (await Error(Entries(), "file")).Code);
        Assert.Equal("operator.archive.name", (await Error(Entries(("file", []), ("file", [])), "file")).Code);
        Assert.Equal("operator.archive.name", (await Error(Entries(("../file", [])), "file")).Code);
        Assert.Equal("operator.archive.name", (await Error(Entries(("file", [])), "../file")).Code);
        Assert.Equal("operator.input.invalid", (await Error(new OperatorList([new OperatorText("file")]), "file")).Code);
        var badData = new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("name", new OperatorText("bad")).Add("data", new OperatorText("!")));
        var invalid = new OperatorList(Entries(("file", [])).Values.Add(badData));
        Assert.Equal("operator.archive.invalid", (await Error(invalid, "file")).Code);
    }

    [Fact]
    public async Task ArchiveEntrySelectionHonorsLimitsAndCancellation()
    {
        var key = "operator.transform.select-archive-entry";
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            Inputs(("value", Entries(("a", []), ("b", []))), ("name", new OperatorText("a"))), Configuration(1)));
        Assert.Equal("operator.resource.limit", error.Code);
        var settings = Configuration() with { MaximumTextCharacters = 5000, MaximumTemplateOutputCharacters = 5000 };
        var data = new OperatorText(new string('A', 4996));
        OperatorList Entry(string name) => new([new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("name", new OperatorText(name)).Add("data", data))]);
        Assert.Equal(data, (await ExecuteNode(key, Inputs(("value", Entry("file")),
            ("name", new OperatorText("file"))), settings))["result"]);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => ExecuteNode(key,
            Inputs(("value", Entry("files")), ("name", new OperatorText("files"))), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExecuteNode(key,
            Inputs(("value", Entries(("a", []))), ("name", new OperatorText("a"))), cancellationToken: cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArchiveEntryCanBeParsedInAnOperatorGraph(bool executionStage)
    {
        var archive = (await Execute("zip", false, Entries(
            ("other", [1]), ("data.csv", Encoding.UTF8.GetBytes("name\nAda")))))["result"];
        var executors = OperatorBuiltInNodeExecutors.CreateAll();
        var suffix = executionStage ? ".execution" : "";
        var decompress = executors.Single(item => item.Capability.Reference.Key == "operator.transform.decompress-zip" + suffix);
        var select = executors.Single(item => item.Capability.Reference.Key == "operator.transform.select-archive-entry" + suffix);
        var convert = executors.Single(item => item.Capability.Reference.Key == "operator.transform.convert" + suffix);
        var parse = executors.Single(item => item.Capability.Reference.Key == "operator.transform.parse-csv" + suffix);
        var decompressId = Guid.NewGuid();
        var selectId = Guid.NewGuid();
        var convertId = Guid.NewGuid();
        var parseId = Guid.NewGuid();
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Archive CSV",
            [
                new OperatorNode(decompressId, "Decompress", decompress.Capability.Reference,
                    ImmutableDictionary<string, OperatorInput>.Empty.Add("value", new OperatorLiteralInput(archive)), None),
                new OperatorNode(selectId, "Select", select.Capability.Reference,
                    ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("value", new OperatorOutputInput(decompressId, "result"))
                        .Add("name", new OperatorLiteralInput(new OperatorText("data.csv"))), None),
                new OperatorNode(convertId, "Decode", convert.Capability.Reference,
                    ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("value", new OperatorOutputInput(selectId, "result"))
                        .Add("format", new OperatorLiteralInput(new OperatorText("base64")))
                        .Add("direction", new OperatorLiteralInput(new OperatorText("decode"))), None),
                new OperatorNode(parseId, "Parse", parse.Capability.Reference,
                    ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("value", new OperatorOutputInput(convertId, "result"))
                        .Add("header", new OperatorLiteralInput(new OperatorBoolean(true))), None)
            ], [], [], [], OperatorErrorPolicy.Stop, None);
        var engine = new OperatorExecutionEngine(executors, new AllowExecution(),
            NullLogger<OperatorExecutionEngine>.Instance);
        var result = await engine.ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, [],
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "archive", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Console);
        var run = result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value.Root.Run);
        Assert.True(run.Status == OperatorRunStatus.Succeeded,
            run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        var output = Assert.Single(run.Outcomes, item => item.NodeId == parseId).Outputs["result"];
        var row = Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(output).Values));
        Assert.Equal(new OperatorText("Ada"), row.Values["name"]);
    }

    [Fact]
    public async Task RoundTripsGzipBinary()
    {
        var input = new OperatorText(Convert.ToBase64String([0, 255, 128, 10]));
        var compressed = (await Execute("gzip", false, input))["result"];
        Assert.Equal(input, (await Execute("gzip", true, compressed))["result"]);
        compressed = (await Execute("xz", false, input))["result"];
        Assert.Equal(input, (await Execute("xz", true, compressed))["result"]);
        const string standardXz = "/Td6WFoAAATm1rRGAgAhARYAAAB0L+WjAQADAP+ACgBCooK+8KuSzwABHARvLJzBH7bzfQEAAAAABFla";
        Assert.Equal(input, (await Execute("xz", true, new OperatorText(standardXz)))["result"]);
        input = new OperatorText("");
        compressed = (await Execute("gzip", false, input))["result"];
        Assert.Equal(input, (await Execute("gzip", true, compressed))["result"]);
        compressed = (await Execute("xz", false, input))["result"];
        Assert.Equal(input, (await Execute("xz", true, compressed))["result"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DecompressesConcatenatedGzipMembers(bool executionStage)
    {
        var first = Gzip([0, 1, 2]);
        var second = GzipWithOptionalHeader([3, 4, 255]);
        var archive = first.Concat(Gzip([])).Concat(second).ToArray();
        var result = (await Execute("gzip", true, Base64(archive), executionStage: executionStage))["result"];
        Assert.Equal(Base64([0, 1, 2, 3, 4, 255]), result);
    }

    [Fact]
    public async Task DecompressesLargeMembersAcrossInflaterBuffers()
    {
        var data = new byte[40_000];
        new Random(1234).NextBytes(data);
        var archive = Gzip(data[..20_000]).Concat(Gzip(data[20_000..])).ToArray();
        Assert.Equal(Base64(data), (await Execute("gzip", true, Base64(archive)))["result"]);
    }

    [Theory]
    [InlineData(8181)]
    [InlineData(8182)]
    [InlineData(8183)]
    public async Task DecompressesGzipWithOptionalHeaderAcrossInputBuffers(int nameLength)
    {
        var gzip = Gzip([1, 2, 3]);
        gzip[3] = 8;
        var archive = gzip[..10].Concat(Enumerable.Repeat((byte)'a', nameLength))
            .Concat(new byte[] { 0 }).Concat(gzip[10..]).ToArray();
        Assert.Equal(Base64([1, 2, 3]), (await Execute("gzip", true, Base64(archive)))["result"]);
    }

    [Fact]
    public async Task DecompressesTarGzipSplitAcrossMembers()
    {
        var archive = Assert.IsType<OperatorText>(
            (await Execute("tar", false, Entries(("file", [1, 2, 3]))))["result"]);
        var tar = Convert.FromBase64String(archive.Value);
        var gzip = Gzip(tar[..333]).Concat(Gzip(tar[333..])).ToArray();
        var result = Assert.IsType<OperatorList>(
            (await Execute("tar-gz", true, Base64(gzip), executionStage: true))["result"]);
        var entry = Assert.IsType<OperatorObject>(Assert.Single(result.Values));
        Assert.Equal(new OperatorText("file"), entry.Values["name"]);
        Assert.Equal(Base64([1, 2, 3]), entry.Values["data"]);
    }

    [Fact]
    public async Task RejectsCorruptOrIncompleteGzipMembersAndTrailingData()
    {
        var first = Gzip([1, 2, 3]);
        var second = GzipWithOptionalHeader([4, 5, 6]);
        var badFirstCrc = (byte[])first.Clone();
        badFirstCrc[^8] ^= 1;
        var badSecondCrc = (byte[])second.Clone();
        badSecondCrc[^8] ^= 1;
        var badSecondSize = (byte[])second.Clone();
        badSecondSize[^4] ^= 1;
        var badHeaderCrc = (byte[])second.Clone();
        badHeaderCrc[19] ^= 1;
        var badFlags = (byte[])second.Clone();
        badFlags[3] |= 0x80;
        var badMethod = (byte[])second.Clone();
        badMethod[2] = 0;
        var unterminatedName = first[..10];
        unterminatedName[3] = 8;
        var unterminatedComment = first[..10];
        unterminatedComment[3] = 16;
        var invalid = new[]
        {
            badFirstCrc.Concat(second).ToArray(),
            first.Concat(badSecondCrc).ToArray(),
            first.Concat(badSecondSize).ToArray(),
            first.Concat(badHeaderCrc).ToArray(),
            first.Concat(badFlags).ToArray(),
            first.Concat(badMethod).ToArray(),
            first.Concat(second[..^1]).ToArray(),
            first.Concat(second[..12]).ToArray(),
            first.Concat(second[..20]).ToArray(),
            first.Concat(unterminatedName).Concat(new byte[] { 1, 2 }).ToArray(),
            first.Concat(unterminatedComment).Concat(new byte[] { 1, 2 }).ToArray(),
            first.Concat(new byte[] { 0x1f }).ToArray(),
            first.Concat(new byte[] { 0, 0, 0 }).ToArray(),
            Convert.FromHexString("1F8B080000000000000303020012D941FF03000000"),
            first.Concat(Convert.FromHexString("1F8B080000000000000303020012D941FF03000000")).ToArray(),
            first[..^8]
        };
        foreach (var bytes in invalid)
        {
            var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                Execute("gzip", true, Base64(bytes)));
            Assert.Equal("operator.archive.invalid", error.Code);
        }
        for (var length = 1; length < second.Length; length++)
        {
            var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                Execute("gzip", true, Base64(first.Concat(second[..length]).ToArray())));
            Assert.Equal("operator.archive.invalid", error.Code);
        }
    }

    [Fact]
    public async Task EnforcesGzipOutputLimitAcrossMembers()
    {
        var limit = Configuration() with
        {
            MaximumTextCharacters = 5000,
            MaximumTemplateOutputCharacters = 5000
        };
        var first = Gzip(new byte[2000]);
        var atLimit = first.Concat(Gzip(new byte[1750])).ToArray();
        Assert.Equal(Base64(new byte[3750]), (await Execute("gzip", true, Base64(atLimit), limit))["result"]);
        var aboveLimit = first.Concat(Gzip(new byte[1751])).ToArray();
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("gzip", true, Base64(aboveLimit), limit));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Fact]
    public async Task DecompressesStandardTarXz()
    {
        const string archive =
            "/Td6WFoAAATm1rRGAgAhARYAAAB0L+Wj4Cf/AGVdADMbyc2KqWBCt72g+5aRElo+J6wb+W0mkNNXS/gSrmNrRFzL+e3bVi20SLxrjVu6pUBZUy45qsSPGwQ/Be0sNzSNKCncxX2D9XZMssstRDoiGKZHF1AoJMLzKuwTnfNGuMoh/4QAAAAAAMem5eQNZmHoAAGBAYBQAACbojyqscRn+wIAAAAABFla";
        var result = Assert.IsType<OperatorList>(
            (await Execute("tar-xz", true, new OperatorText(archive)))["result"]);
        var entry = Assert.IsType<OperatorObject>(Assert.Single(result.Values));
        Assert.Equal(new OperatorText("folder/file.bin"), entry.Values["name"]);
        Assert.Equal(new OperatorText(Convert.ToBase64String([0, 255, 128, 10])), entry.Values["data"]);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar")]
    [InlineData("tar-gz")]
    [InlineData("tar-xz")]
    public async Task RoundTripsEmptyArchives(string format)
    {
        var archive = (await Execute(format, false, Entries()))["result"];
        var result = Assert.IsType<OperatorList>((await Execute(format, true, archive))["result"]);
        Assert.Empty(result.Values);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("tar")]
    [InlineData("gzip")]
    [InlineData("tar-gz")]
    [InlineData("xz")]
    [InlineData("tar-xz")]
    public async Task RejectsMalformedAndTruncatedArchives(string format)
    {
        var input = format is "gzip" or "xz"
            ? (OperatorValue)new OperatorText("AQID")
            : Entries(("x", [1, 2, 3]));
        var compressed = Assert.IsType<OperatorText>((await Execute(format, false, input))["result"]);
        var bytes = Convert.FromBase64String(compressed.Value);
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(format, true, new OperatorText(Convert.ToBase64String(bytes[..(bytes.Length / 2)]))));
        Assert.Equal("operator.archive.invalid", exception.Code);
        exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(format, true, new OperatorText("not-base64!")));
        Assert.Equal("operator.archive.invalid", exception.Code);
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData("/absolute")]
    [InlineData("folder\\file")]
    [InlineData("folder/../file")]
    [InlineData("C:drive")]
    public async Task RejectsUnsafeNames(string name)
    {
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("zip", false, Entries((name, [1]))));
        Assert.Equal("operator.archive.name", exception.Code);
        Assert.DoesNotContain(name, exception.Message);
    }

    [Fact]
    public async Task RejectsDuplicateAndNonRegularEntriesOnRead()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            zip.CreateEntry("duplicate");
            zip.CreateEntry("duplicate");
        }
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("zip", true, new OperatorText(Convert.ToBase64String(buffer.ToArray()))));
        Assert.Equal("operator.archive.name", error.Code);

        using var tarBytes = new MemoryStream();
        using (var writer = new TarWriter(tarBytes, leaveOpen: true))
        {
            writer.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "link") { LinkName = "target" });
        }
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("tar", true, new OperatorText(Convert.ToBase64String(tarBytes.ToArray()))));
        Assert.Equal("operator.archive.invalid", error.Code);
    }

    [Fact]
    public async Task RejectsDuplicateInputsAndCorruptChecksums()
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("tar", false, Entries(("a", []), ("a", []))));
        Assert.Equal("operator.archive.name", error.Code);

        var gzip = Assert.IsType<OperatorText>((await Execute("gzip", false, new OperatorText("AQID")))["result"]);
        var bytes = Convert.FromBase64String(gzip.Value);
        bytes[^8] ^= 1;
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("gzip", true, new OperatorText(Convert.ToBase64String(bytes))));
        Assert.Equal("operator.archive.invalid", error.Code);

        var archive = Assert.IsType<OperatorText>((await Execute("tar", false, Entries(("a", [1]))))["result"]);
        bytes = Convert.FromBase64String(archive.Value);
        bytes[0] ^= 1;
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("tar", true, new OperatorText(Convert.ToBase64String(bytes))));
        Assert.Equal("operator.archive.invalid", error.Code);

        archive = Assert.IsType<OperatorText>((await Execute("zip", false, Entries(("a", [1]))))["result"]);
        bytes = Convert.FromBase64String(archive.Value);
        var central = bytes.AsSpan().IndexOf(new byte[] { 0x50, 0x4b, 0x01, 0x02 });
        Assert.True(central >= 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(central + 16), 0);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("zip", true, new OperatorText(Convert.ToBase64String(bytes))));
        Assert.Equal("operator.archive.invalid", error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8191)]
    [InlineData(8192)]
    [InlineData(8193)]
    [InlineData(16385)]
    public async Task ValidatesZipChecksumAcrossBufferBoundaries(int length)
    {
        var data = new byte[length];
        new Random(1234).NextBytes(data);
        var archive = Assert.IsType<OperatorText>((await Execute("zip", false, Entries(("file", data))))["result"]);
        var entries = Assert.IsType<OperatorList>((await Execute("zip", true, archive))["result"]);
        Assert.Equal(Base64(data), Assert.IsType<OperatorObject>(Assert.Single(entries.Values)).Values["data"]);

        var bytes = Convert.FromBase64String(archive.Value);
        var central = bytes.AsSpan().IndexOf(new byte[] { 0x50, 0x4b, 0x01, 0x02 });
        Assert.True(central >= 0);
        bytes[central + 16] ^= 1;
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("zip", true, Base64(bytes)));
        Assert.Equal("operator.archive.invalid", error.Code);
    }

    [Fact]
    public async Task EnforcesLimitsAndCancellation()
    {
        var limited = Configuration(1);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("zip", false, Entries(("a", []), ("b", [])), limited));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10)]
    public void RejectsInvalidXzPresets(int preset)
    {
        Assert.Throws<ArgumentException>(() =>
            OperatorArchiveNodeExecutors.CreateAll(Configuration() with { XzCompressionPreset = preset }));
    }

    [Fact]
    public async Task HonorsExactConfiguredByteBoundary()
    {
        var limit = Configuration() with
        {
            MaximumTextCharacters = 5000,
            MaximumTemplateOutputCharacters = 5000
        };
        var atLimit = new OperatorText(Convert.ToBase64String(new byte[3750]));
        var archive = (await Execute("gzip", false, atLimit, limit))["result"];
        Assert.Equal(atLimit, (await Execute("gzip", true, archive, limit))["result"]);
        var aboveLimit = new OperatorText(Convert.ToBase64String(new byte[3751]));
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("gzip", false, aboveLimit, limit));
        Assert.Equal("operator.resource.limit", error.Code);
        var bomb = new OperatorText(Convert.ToBase64String(new byte[1_000_000]));
        var compressed = (await Execute("gzip", false, bomb))["result"];
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("gzip", true, compressed, Configuration() with { MaximumTextCharacters = 5000,
                MaximumRandomTextLength = 1024, MaximumRegexPatternCharacters = 2048,
                MaximumTemplateOutputCharacters = 5000 }));
        Assert.Equal("operator.resource.limit", error.Code);
        compressed = (await Execute("xz", false, bomb))["result"];
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("xz", true, compressed, Configuration() with { MaximumTextCharacters = 5000,
                MaximumRandomTextLength = 1024, MaximumRegexPatternCharacters = 2048,
                MaximumTemplateOutputCharacters = 5000 }));
        Assert.Equal("operator.resource.limit", error.Code);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute("zip", false, Entries(("a", [])), cancellationToken: cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute("xz", false, new OperatorText("AQID"), cancellationToken: cancellation.Token));
    }

    private static OperatorBuiltInNodeConfiguration Configuration(int count = 10_000) => new()
    {
        MaximumTextCharacters = 2_000_000,
        MaximumListItems = count,
        MaximumGeneratorItems = Math.Min(1000, count),
        MaximumRegexItems = Math.Min(10_000, count),
        MaximumTemplateValues = Math.Min(1000, count),
        MaximumTemplateExpansions = Math.Min(1000, count),
        MaximumCalculationVariables = Math.Min(256, count)
    };

    private static OperatorList Entries(params (string Name, byte[] Data)[] entries) => new(
        entries.Select(entry => (OperatorValue)new OperatorObject(
            ImmutableDictionary<string, OperatorValue>.Empty
                .Add("name", new OperatorText(entry.Name))
                .Add("data", new OperatorText(Convert.ToBase64String(entry.Data))))).ToImmutableArray());

    private static OperatorText Base64(byte[] bytes) => new(Convert.ToBase64String(bytes));

    private static ImmutableDictionary<string, OperatorValue> Inputs(params (string Name, OperatorValue Value)[] values) =>
        values.ToImmutableDictionary(value => value.Name, value => value.Value, StringComparer.Ordinal);

    private static async Task<ImmutableDictionary<string, OperatorValue>> ExecuteNode(
        string key, ImmutableDictionary<string, OperatorValue> inputs, Option<OperatorBuiltInNodeConfiguration> configuration = default,
        CancellationToken cancellationToken = default)
    {
        var executor = OperatorBuiltInNodeExecutors.CreateAll(configuration: configuration.GetOrElse(Configuration()))
            .Single(item => item.Capability.Reference.Key == key);
        var id = Guid.NewGuid();
        var execution = new OperatorNodeExecution(new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            inputs, "test");
        return (await executor.ExecuteAsync(execution, cancellationToken))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), result => result);
    }

    private static byte[] Gzip(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionMode.Compress, true))
        {
            gzip.Write(bytes);
        }
        return output.ToArray();
    }

    private static byte[] GzipWithOptionalHeader(byte[] bytes)
    {
        var gzip = Gzip(bytes);
        gzip[3] = 0x1e;
        var header = gzip[..10].Concat(new byte[] { 3, 0, 10, 20, 30, 65, 0, 66, 0 }).ToArray();
        var crc = new Crc32();
        crc.Update(header);
        var checksum = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(checksum, unchecked((ushort)crc.Value));
        return header.Concat(checksum).Concat(gzip[10..]).ToArray();
    }

    private static async Task<ImmutableDictionary<string, OperatorValue>> Execute(
        string format, bool decompress, OperatorValue value, OperatorBuiltInNodeConfiguration? configuration = null,
        bool executionStage = false, CancellationToken cancellationToken = default)
    {
        var key = $"operator.transform.{(decompress ? "decompress" : "compress")}-{format}"
            + (executionStage ? ".execution" : "");
        var executor = OperatorArchiveNodeExecutors.CreateAll(configuration ?? Configuration())
            .Single(item => item.Capability.Reference.Key == key);
        var id = Guid.NewGuid();
        var execution = new OperatorNodeExecution(
            new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty.Add("value", value), "test");
        var result = await executor.ExecuteAsync(execution, cancellationToken);
        return result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), result => result);
    }

    private sealed class AllowExecution : IOperatorExecutionAuthorization
    {
        public ValueTask<Validation<ValueTuple>> ValidateAsync(
            OperatorCapability capability, OperatorRunContext context, CancellationToken cancellationToken) =>
            new(Valid(new ValueTuple()));
    }
}
