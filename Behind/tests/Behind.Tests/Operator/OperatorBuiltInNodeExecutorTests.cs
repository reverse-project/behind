using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Domain;

namespace Behind.Tests.Operator;

public sealed class OperatorBuiltInNodeExecutorTests
{
    [Fact]
    public void BuiltInsExposeRealGeneratorAndTransformerCapabilities()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll();

        Assert.Equal(executors.Length, executors.Select(executor => executor.Capability.Reference.Key).Distinct().Count());
        Assert.All(
            executors.Where(executor => executor.Capability.Kind == OperatorNodeKind.Transformer
                && !executor.Capability.Reference.Key.EndsWith(".execution", StringComparison.Ordinal)),
            executor => Assert.Equal(OperatorStage.DataCollection, executor.Capability.Stage));
        Assert.All(
            executors.Where(executor => executor.Capability.Kind == OperatorNodeKind.Transformer
                && !executor.Capability.Reference.Key.EndsWith(".execution", StringComparison.Ordinal)),
            executor => Assert.Contains(executors, candidate =>
                candidate.Capability.Reference.Key == executor.Capability.Reference.Key + ".execution"));
        Assert.All(
            executors.Where(executor => executor.Capability.Reference.Key.EndsWith(".execution", StringComparison.Ordinal)),
            executor => Assert.Equal(OperatorStage.Execution, executor.Capability.Stage));
        Assert.Equal(
            new[] { new OperatorPort("result", OperatorDataType.Text, false), new OperatorPort("items", OperatorDataType.TextList, false) },
            executors.Single(executor => executor.Capability.Reference.Key == "operator.generator.random-text").Capability.Outputs);
        Assert.Equal(
            new[]
            {
                new OperatorPort("number", OperatorDataType.Number, false),
                new OperatorPort("text", OperatorDataType.Text, false),
                new OperatorPort("numbers", OperatorDataType.List, false),
                new OperatorPort("texts", OperatorDataType.TextList, false)
            },
            executors.Single(executor => executor.Capability.Reference.Key == "operator.generator.counter").Capability.Outputs);
        Assert.Equal(
            new[]
            {
                new OperatorPort("text", OperatorDataType.Text, true),
                new OperatorPort("unix", OperatorDataType.Number, true),
                new OperatorPort("dateTime", OperatorDataType.DateTime, true),
                new OperatorPort("date", OperatorDataType.Date, true),
                new OperatorPort("time", OperatorDataType.Time, true)
            },
            executors.Single(executor => executor.Capability.Reference.Key == "operator.generator.timestamp").Capability.Outputs);
        var counter = executors.Single(executor => executor.Capability.Reference.Key == "operator.generator.counter").Capability;
        Assert.False(counter.HasSideEffects);
        Assert.Equal(OperatorRetrySafety.Idempotent, counter.RetrySafety);
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.generator.random-text");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.generator.counter");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.generator.uuid");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.generator.timestamp");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.merge");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.regex-filter");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.template");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.hash");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.hmac");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.string");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.convert");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.datetime");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.date.add");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.date.format");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.time.add");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.time.format");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.datetime.add");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.datetime.format");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.transform.calculate");
        Assert.Contains(executors.Single(executor => executor.Capability.Reference.Key == "operator.transform.hmac")
            .Capability.RequiredPermissions, permission => permission == "Operator.Read");
    }

    [Fact]
    public async Task SplitTextCanBecomeClassificationRecords()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll().ToDictionary(item => item.Capability.Reference.Key);
        var split = await Execute(executors["operator.transform.string"], Inputs(
            ("value", new OperatorText(" one, two ")),
            ("operation", new OperatorText("split")),
            ("separator", new OperatorText(",")),
            ("trimItems", new OperatorBoolean(true))));
        var result = await Execute(executors["operator.transform.text-records"], Inputs(
            ("values", split["texts"]),
            ("field", new OperatorText("name"))));
        var records = Assert.IsType<OperatorList>(result["result"]);
        Assert.Equal(2, records.Values.Length);
        var first = Assert.IsType<OperatorObject>(records.Values[0]);
        Assert.Equal(new OperatorText("one"), first.Values["name"]);
        var key = OperatorClassificationExtensions.MatchKey(first, ["name"])
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var predicate = new OperatorObject(Inputs(
            ("field", new OperatorText("name")),
            ("operator", new OperatorText("equals")),
            ("value", new OperatorText("one"))));
        var rule = await Execute(new OperatorClassificationRuleExecutor(), Inputs(
            ("items", records),
            ("matchingKeys", new OperatorTextList(["name"])),
            ("predicate", predicate)));
        Assert.Equal(new OperatorBoolean(true), Assert.IsType<OperatorObject>(rule["result"]).Values[key]);

        var empty = await Execute(executors["operator.transform.text-records"], Inputs(
            ("values", new OperatorTextList([]))));
        Assert.Empty(Assert.IsType<OperatorList>(empty["result"]).Values);
        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(executors["operator.transform.text-records"], Inputs(
            ("values", new OperatorTextList(["a"])), ("field", new OperatorText(" ")))));
        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(executors["operator.transform.text-records"], Inputs(
            ("values", new OperatorTextList(["a"])), ("field", new OperatorText("a.b")))));
    }

    [Fact]
    public async Task TextRecordsEnforcesConfiguredItemLimit()
    {
        var configuration = new OperatorBuiltInNodeConfiguration
        {
            MaximumListItems = 2,
            MaximumGeneratorItems = 2,
            MaximumRegexItems = 2,
            MaximumTemplateValues = 2,
            MaximumTemplateExpansions = 2,
            MaximumCalculationVariables = 2
        };
        var executor = OperatorBuiltInNodeExecutors.CreateAll(configuration: configuration)
            .Single(item => item.Capability.Reference.Key == "operator.transform.text-records");
        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(executor,
            Inputs(("values", new OperatorTextList(["a", "b", "c"])))));
    }

    [Fact]
    public void ExecutionStageTransformCanConsumeIntegrationOutputWhileCollectionVariantCannot()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll();
        var collectionTransform = executors.Single(executor =>
            executor.Capability.Reference.Key == "operator.transform.string");
        var executionTransform = executors.Single(executor =>
            executor.Capability.Reference.Key == "operator.transform.string.execution");
        var integration = new OperatorCapability(
            new OperatorCapabilityReference("test.integration", new Version(1, 0, 0)),
            "test.integration",
            OperatorNodeKind.Integration,
            OperatorStage.Execution,
            [],
            [new OperatorPort("response", OperatorDataType.Text, false)],
            ImmutableHashSet.Create(OperatorHost.Web, OperatorHost.Console),
            [],
            false,
            OperatorRetrySafety.Idempotent);
        var integrationId = Guid.NewGuid();

        OperatorGraph Graph(OperatorCapability transform)
        {
            var transformId = Guid.NewGuid();
            return new OperatorGraph(
                new VersionedKey<Guid>(Guid.NewGuid(), 1),
                "HTTP transform",
                [
                    new OperatorNode(integrationId, "HTTP", integration.Reference, ImmutableDictionary<string, OperatorInput>.Empty, None),
                    new OperatorNode(transformId, "Normalize", transform.Reference,
                        ImmutableDictionary<string, OperatorInput>.Empty
                            .Add("value", new OperatorOutputInput(integrationId, "response"))
                            .Add("operation", new OperatorLiteralInput(new OperatorText("lower"))),
                        None)
                ],
                [],
                [],
                [],
                OperatorErrorPolicy.Stop,
                None);
        }

        Assert.True(Graph(executionTransform.Capability).Resolve(
            [integration, executionTransform.Capability], OperatorHost.Web).IsValid);
        Assert.False(Graph(collectionTransform.Capability).Resolve(
            [integration, collectionTransform.Capability], OperatorHost.Web).IsValid);
    }

    [Fact]
    public async Task GeneratorsUseBoundedRandomnessCounterStateUuidAndRunClock()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll().ToDictionary(item => item.Capability.Reference.Key);
        var random = await Execute(executors["operator.generator.random-text"], Inputs(
            ("length", new OperatorNumber(24)),
            ("alphabet", new OperatorText("custom")),
            ("characters", new OperatorText("ab"))));
        var randomText = Assert.IsType<OperatorText>(random["result"]);
        Assert.Equal(new[] { "result" }, random.Keys);
        Assert.Equal(24, randomText.Value.Length);
        Assert.All(randomText.Value, character => Assert.Contains(character, "ab"));

        var randomList = await Execute(executors["operator.generator.random-text"], Inputs(
            ("length", new OperatorNumber(4)),
            ("count", new OperatorNumber(3)),
            ("alphabet", new OperatorText("digits"))));
        var randomItems = Assert.IsType<OperatorTextList>(randomList["items"]).Values;
        Assert.Equal(new[] { "items" }, randomList.Keys);
        Assert.Equal(3, randomItems.Length);
        Assert.All(randomItems, item => Assert.Equal(4, item.Length));

        var counter = executors["operator.generator.counter"];
        var counterNodeId = Guid.NewGuid();
        var first = await Execute(counter, Inputs(("start", new OperatorNumber(10)), ("step", new OperatorNumber(2))),
            nodeId: counterNodeId);
        Assert.Equal(new[] { "number" }, first.Keys);
        Assert.Equal(new OperatorNumber(10), first["number"]);
        var repeatedInvocation = await Execute(counter,
            Inputs(("start", new OperatorNumber(10)), ("step", new OperatorNumber(2))),
            nodeId: counterNodeId);
        Assert.Equal(new OperatorNumber(10), repeatedInvocation["number"]);
        var counterList = await Execute(counter, Inputs(
            ("start", new OperatorNumber(10)),
            ("step", new OperatorNumber(2)),
            ("count", new OperatorNumber(3))));
        var numberItems = Assert.IsType<OperatorList>(counterList["numbers"]).Values;
        Assert.Equal(new[] { "numbers" }, counterList.Keys);
        Assert.Equal(new OperatorValue[] { new OperatorNumber(10), new OperatorNumber(12), new OperatorNumber(14) }, numberItems);
        var paddedSingle = await Execute(counter, Inputs(
            ("start", new OperatorNumber(7)),
            ("pad", new OperatorNumber(3))));
        Assert.Equal(new OperatorText("007"), paddedSingle["text"]);
        var padded = await Execute(counter, Inputs(
            ("start", new OperatorNumber(-3)),
            ("step", new OperatorNumber(2)),
            ("count", new OperatorNumber(2)),
            ("pad", new OperatorNumber(3))));
        Assert.Equal(new[] { "-003", "-001" }, Assert.IsType<OperatorTextList>(padded["texts"]).Values);

        var uuid = Assert.IsType<OperatorText>((await Execute(executors["operator.generator.uuid"]))["result"]);
        Assert.True(Guid.TryParseExact(uuid.Value, "D", out _));
        var uuids = Assert.IsType<OperatorTextList>((await Execute(
            executors["operator.generator.uuid"],
            Inputs(("count", new OperatorNumber(2)))))["items"]).Values;
        Assert.Equal(2, uuids.Length);
        Assert.All(uuids, value => Assert.True(Guid.TryParseExact(value, "D", out _)));

        var clock = DateTimeOffset.Parse("2025-01-02T03:04:05+02:00");
        var timestamp = await Execute(executors["operator.generator.timestamp"],
            Inputs(("format", new OperatorText("yyyy-MM-dd HH:mm"))), clock: clock);
        Assert.Equal(new OperatorText("2025-01-02 01:04"), timestamp["text"]);
        Assert.Equal(new OperatorNumber(clock.ToUnixTimeSeconds()), timestamp["unix"]);
        Assert.Equal(new OperatorDateTime(clock.ToUniversalTime()), timestamp["dateTime"]);
        Assert.Equal(TimeSpan.Zero, ((OperatorDateTime)timestamp["dateTime"]).Value.Offset);
        Assert.Equal(new OperatorDate(new DateOnly(2025, 1, 2)), timestamp["date"]);
        Assert.Equal(new OperatorTime(new TimeOnly(1, 4, 5)), timestamp["time"]);
        var unix = await Execute(executors["operator.generator.timestamp"], Inputs(
            ("format", new OperatorText("unix"))), clock: clock);
        Assert.Equal(new OperatorText(clock.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)), unix["text"]);
    }

    [Theory]
    [InlineData("base64", "héllo /?", "aMOpbGxvIC8/")]
    [InlineData("base64url", "héllo /?", "aMOpbGxvIC8_")]
    [InlineData("hex", "hé", "68c3a9")]
    [InlineData("url", "a b&c/é", "a%20b%26c%2F%C3%A9")]
    [InlineData("form-url", "a b&c", "a+b%26c")]
    [InlineData("html", "<a href=\"x\">&</a>", "&lt;a href=&quot;x&quot;&gt;&amp;&lt;/a&gt;")]
    [InlineData("json-string", "say \"hi\"\n", "say \\\"hi\\\"\\n")]
    public async Task ConvertEncodesAndDecodesKnownFormats(string format, string plain, string encoded)
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll().ToDictionary(executor => executor.Capability.Reference.Key);
        var result = await Execute(executors["operator.transform.convert"], Inputs(
            ("value", new OperatorText(plain)), ("format", new OperatorText(format)), ("direction", new OperatorText("encode"))));
        Assert.Equal(new OperatorText(encoded), result["result"]);
        var decoded = await Execute(executors["operator.transform.convert"], Inputs(
            ("values", new OperatorTextList([encoded, encoded])), ("format", new OperatorText(format)), ("direction", new OperatorText("decode"))));
        Assert.Equal(new[] { plain, plain }, ((OperatorTextList)decoded["texts"]).Values.ToArray());
    }

    [Fact]
    public async Task ConvertRejectsInvalidEncodedInput()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll().ToDictionary(executor => executor.Capability.Reference.Key);
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(executors["operator.transform.convert"], Inputs(
            ("value", new OperatorText("not base64!")), ("format", new OperatorText("base64")), ("direction", new OperatorText("decode")))));
        Assert.Equal("operator.transform.convert.invalid", exception.Code);
    }

    [Fact]
    public async Task MergeRegexAndTemplateTransformTextWithoutSilentlyDroppingBadInputs()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll().ToDictionary(item => item.Capability.Reference.Key);
        var merged = await Execute(executors["operator.transform.merge"], Inputs(
            ("values", new OperatorTextList(["red", "green", "blue"])),
            ("mode", new OperatorText("concat")),
            ("separator", new OperatorText(" / "))));
        Assert.Equal(new OperatorText("red / green / blue"), merged["result"]);

        var filtered = await Execute(executors["operator.transform.regex-filter"], Inputs(
            ("values", new OperatorTextList(["abc-1", "skip", "xyz-2"])),
            ("pattern", new OperatorText("^[a-z]{3}-\\d$"))));
        Assert.Equal(new[] { "abc-1", "xyz-2" }, Assert.IsType<OperatorTextList>(filtered["result"]).Values);

        var rendered = await Execute(executors["operator.transform.template"], Inputs(
            ("template", new OperatorText("Hello {{user}}, {{count}}")),
            ("values", new OperatorTextList(["user=Ada", "count=3"]))));
        Assert.Equal(new OperatorText("Hello Ada, 3"), rendered["result"]);

        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(
            executors["operator.transform.template"],
            Inputs(
                ("template", new OperatorText("{{missing}}")),
                ("values", new OperatorTextList([])))));
    }

    [Fact]
    public async Task HashHmacAndStringOperationsUseExplicitAlgorithmsAndSecretResolution()
    {
        var hash = OperatorBuiltInNodeExecutors.CreateAll().Single(item => item.Capability.Reference.Key == "operator.transform.hash");
        var hashResult = await Execute(hash, Inputs(("value", new OperatorText("abc"))));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Assert.IsType<OperatorText>(hashResult["result"]).Value);

        var hmac = OperatorBuiltInNodeExecutors.CreateAll(new SecretResolver(Encoding.UTF8.GetBytes("key")))
            .Single(item => item.Capability.Reference.Key == "operator.transform.hmac");
        var hmacResult = await Execute(hmac, Inputs(
            ("value", new OperatorText("The quick brown fox jumps over the lazy dog")),
            ("key", new OperatorSecretReference("test", "hmac-key"))));
        Assert.Equal("f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8",
            Assert.IsType<OperatorText>(hmacResult["result"]).Value);

        var stringTransform = OperatorBuiltInNodeExecutors.CreateAll().Single(item => item.Capability.Reference.Key == "operator.transform.string");
        var transformed = await Execute(stringTransform, Inputs(
            ("value", new OperatorText("hello cat")),
            ("operation", new OperatorText("replace")),
            ("search", new OperatorText("cat")),
            ("replacement", new OperatorText("world"))));
        Assert.Equal(new OperatorText("hello world"), transformed["result"]);

        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(
            OperatorBuiltInNodeExecutors.CreateAll().Single(item => item.Capability.Reference.Key == "operator.transform.hmac"),
            Inputs(("value", new OperatorText("x")), ("key", new OperatorSecretReference("test", "secret")))));
    }

    [Fact]
    public async Task BinaryHashUsesDecodedBytesAndSupportsBothStages()
    {
        byte[] bytes = [0, 0xff, 0x80, 0x42];
        var executors = OperatorBuiltInNodeExecutors.CreateAll().ToDictionary(item => item.Capability.Reference.Key);
        var input = new OperatorText(Convert.ToBase64String(bytes));
        var result = await Execute(executors["operator.transform.hash-base64"], Inputs(("value", input)));
        Assert.Equal(new OperatorText(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()), result["result"]);
        result = await Execute(executors["operator.transform.hash-base64.execution"], Inputs(
            ("value", input), ("algorithm", new OperatorText("SHA512")), ("encoding", new OperatorText("base64"))));
        Assert.Equal(new OperatorText(Convert.ToBase64String(SHA512.HashData(bytes))), result["result"]);
        result = await Execute(executors["operator.transform.hash-base64"], Inputs(("value", new OperatorText(""))));
        Assert.Equal(new OperatorText(Convert.ToHexString(SHA256.HashData([])).ToLowerInvariant()), result["result"]);
    }

    [Fact]
    public async Task BinaryHashRejectsInvalidInputAndRespectsLimitsAndCancellation()
    {
        var settings = new OperatorBuiltInNodeConfiguration
        {
            MaximumTextCharacters = 64,
            MaximumRandomTextLength = 64,
            MaximumAlphabetCharacters = 64,
            MaximumRegexPatternCharacters = 64,
            MaximumTemplateOutputCharacters = 64,
            MaximumDateTimeFormatCharacters = 64,
            MaximumCalculationExpressionCharacters = 64
        };
        var hash = OperatorBuiltInNodeExecutors.CreateAll(configuration: settings)
            .Single(item => item.Capability.Reference.Key == "operator.transform.hash-base64");
        var invalid = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(hash,
            Inputs(("value", new OperatorText("!")))));
        Assert.Equal("operator.transform.hash.base64", invalid.Code);
        Assert.IsType<OperatorText>((await Execute(hash,
            Inputs(("value", new OperatorText(new string('A', 64))))))["result"]);
        var limit = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(hash,
            Inputs(("value", new OperatorText(new string('A', 68))))));
        Assert.Equal("operator.resource.limit", limit.Code);
        limit = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(hash,
            Inputs(("value", new OperatorText("AA==")), ("algorithm", new OperatorText("SHA512")))));
        Assert.Equal("operator.resource.limit", limit.Code);
        var invalidAlgorithm = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(hash,
            Inputs(("value", new OperatorText("AA==")), ("algorithm", new OperatorText("unsupported")))));
        Assert.Equal("operator.transform.hash.algorithm", invalidAlgorithm.Code);
        var invalidEncoding = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(hash,
            Inputs(("value", new OperatorText("AA==")), ("encoding", new OperatorText("unsupported")))));
        Assert.Equal("operator.transform.hash.encoding", invalidEncoding.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute(hash,
            Inputs(("value", new OperatorText("AA=="))), cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task AuditorCollectionTransformsPreserveSourceListsAndApplyOptions()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll(new SecretResolver(Encoding.UTF8.GetBytes("key")))
            .ToDictionary(item => item.Capability.Reference.Key);

        var merge = await Execute(executors["operator.transform.merge"], Inputs(
            ("source", new OperatorList([new OperatorText("red"), new OperatorNumber(2), new OperatorText("red")])),
            ("distinct", new OperatorBoolean(true))));
        Assert.Equal(
            new OperatorValue[] { new OperatorText("red"), new OperatorNumber(2) },
            Assert.IsType<OperatorList>(merge["items"]).Values);

        var concat = await Execute(executors["operator.transform.merge"], Inputs(
            ("value", new OperatorText("head")),
            ("values", new OperatorTextList(["a", "b"])),
            ("mode", new OperatorText("concat")),
            ("separator", new OperatorText("|"))));
        Assert.Equal(new OperatorText("head|a|b"), concat["result"]);

        var excluded = await Execute(executors["operator.transform.regex-filter"], Inputs(
            ("value", new OperatorText("One\r\ntwo\nONE")),
            ("pattern", new OperatorText("^one$")),
            ("mode", new OperatorText("exclude")),
            ("ignoreCase", new OperatorBoolean(true))));
        Assert.Equal(new OperatorText("two"), excluded["text"]);

        var included = await Execute(executors["operator.transform.regex-filter"], Inputs(
            ("values", new OperatorTextList(["Ada", "bob", "ADA"])),
            ("pattern", new OperatorText("^ada$")),
            ("ignoreCase", new OperatorBoolean(true))));
        Assert.Equal(new[] { "Ada", "ADA" }, Assert.IsType<OperatorTextList>(included["result"]).Values);

        var expanded = await Execute(executors["operator.transform.template"], Inputs(
            ("template", new OperatorText("{{ name }}:{{ count }}")),
            ("parameters", new OperatorObject(new Dictionary<string, OperatorValue>(StringComparer.Ordinal)
            {
                ["name"] = new OperatorTextList(["Ada", "Bob"]),
                ["count"] = new OperatorNumber(3)
            }.ToImmutableDictionary(StringComparer.Ordinal)))));
        Assert.Equal(new[] { "Ada:3", "Bob:3" }, Assert.IsType<OperatorTextList>(expanded["items"]).Values);

        var escaped = await Execute(executors["operator.transform.template"], Inputs(
            ("template", new OperatorText("{{name}}")),
            ("values", new OperatorTextList(["name=O'Reilly"])),
            ("escape", new OperatorText("sql-string"))));
        Assert.Equal(new OperatorText("'O''Reilly'"), escaped["result"]);

        var hashes = await Execute(executors["operator.transform.hash"], Inputs(
            ("values", new OperatorTextList(["abc"])),
            ("algorithm", new OperatorText("MD5")),
            ("encoding", new OperatorText("hex-upper"))));
        Assert.Equal(new[] { "900150983CD24FB0D6963F7D28E17F72" },
            Assert.IsType<OperatorTextList>(hashes["texts"]).Values);

        var base64Url = await Execute(executors["operator.transform.hash"], Inputs(
            ("value", new OperatorText("abc")),
            ("encoding", new OperatorText("base64url"))));
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("abc"));
        Assert.Equal(Convert.ToBase64String(digest).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
            Assert.IsType<OperatorText>(base64Url["result"]).Value);

        var hmac = await Execute(OperatorBuiltInNodeExecutors.CreateAll()
                .Single(item => item.Capability.Reference.Key == "operator.transform.hmac"), Inputs(
            ("value", new OperatorText("The quick brown fox jumps over the lazy dog")),
            ("keyText", new OperatorText("key"))));
        Assert.Equal("f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8",
            Assert.IsType<OperatorText>(hmac["result"]).Value);

        var hmacList = await Execute(OperatorBuiltInNodeExecutors.CreateAll()
                .Single(item => item.Capability.Reference.Key == "operator.transform.hmac"), Inputs(
            ("values", new OperatorTextList(["abc", "xyz"])),
            ("keyText", new OperatorText("fixture-key")),
            ("algorithm", new OperatorText("SHA1")),
            ("encoding", new OperatorText("base64"))));
        Assert.Equal(2, Assert.IsType<OperatorTextList>(hmacList["texts"]).Values.Length);

        if (SHA3_256.IsSupported)
        {
            var sha3 = await Execute(executors["operator.transform.hash"], Inputs(
                ("value", new OperatorText("abc")),
                ("algorithm", new OperatorText("SHA3-256"))));
            Assert.Equal(Convert.ToHexString(SHA3_256.HashData(Encoding.UTF8.GetBytes("abc"))).ToLowerInvariant(),
                Assert.IsType<OperatorText>(sha3["result"]).Value);
        }

        var emptyMerge = await Execute(executors["operator.transform.merge"], Inputs(
            ("values", new OperatorTextList([]))));
        Assert.Empty(Assert.IsType<OperatorList>(emptyMerge["items"]).Values);

        var emptyHash = await Execute(executors["operator.transform.hash"], Inputs(
            ("values", new OperatorTextList([]))));
        Assert.Empty(Assert.IsType<OperatorTextList>(emptyHash["texts"]).Values);
    }

    [Fact]
    public async Task AuditorStringDateAndCalculateOperationsHandleListsAndBoundaries()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll().ToDictionary(item => item.Capability.Reference.Key);
        var extracted = await Execute(executors["operator.transform.string"], Inputs(
            ("values", new OperatorTextList(["Name=Ada", "name=Bob"])),
            ("operation", new OperatorText("regex-extract")),
            ("pattern", new OperatorText("name=(?<person>[a-z]+)")),
            ("group", new OperatorText("person")),
            ("all", new OperatorBoolean(true)),
            ("ignoreCase", new OperatorBoolean(true))));
        Assert.Equal(new[] { "Ada", "Bob" }, Assert.IsType<OperatorTextList>(extracted["texts"]).Values);

        var split = await Execute(executors["operator.transform.string"], Inputs(
            ("value", new OperatorText(" a,, b ")),
            ("operation", new OperatorText("split")),
            ("separator", new OperatorText(",")),
            ("trimItems", new OperatorBoolean(true)),
            ("removeEmpty", new OperatorBoolean(true))));
        Assert.Equal(new[] { "a", "b" }, Assert.IsType<OperatorTextList>(split["texts"]).Values);

        var graphemeLength = await Execute(executors["operator.transform.string"], Inputs(
            ("value", new OperatorText("A\u030A")),
            ("operation", new OperatorText("length"))));
        Assert.Equal(new OperatorNumber(1), graphemeLength["number"]);

        var startOfWeek = await Execute(executors["operator.transform.datetime"], Inputs(
            ("value", new OperatorText("2024-05-15T12:34:56Z")),
            ("operation", new OperatorText("startOf")),
            ("unit", new OperatorText("week")),
            ("format", new OperatorText("yyyy-MM-dd"))));
        Assert.Equal(new OperatorText("2024-05-13"), startOfWeek["result"]);

        var unixMilliseconds = await Execute(executors["operator.transform.datetime"], Inputs(
            ("values", new OperatorTextList(["1970-01-01T00:00:01Z", "1970-01-01T00:00:02Z"])),
            ("operation", new OperatorText("format")),
            ("format", new OperatorText("unixms"))));
        Assert.Equal(
            new OperatorValue[] { new OperatorNumber(1000), new OperatorNumber(2000) },
            Assert.IsType<OperatorList>(unixMilliseconds["numbers"]).Values);

        var invalidDates = await Execute(executors["operator.transform.datetime"], Inputs(
            ("values", new OperatorTextList(["not-a-date"])),
            ("operation", new OperatorText("isValid"))));
        Assert.Equal(new OperatorValue[] { new OperatorBoolean(false) },
            Assert.IsType<OperatorList>(invalidDates["booleans"]).Values);

        var omittedInvalidDate = await Execute(executors["operator.transform.datetime"], Inputs(
            ("values", new OperatorTextList(["not-a-date"])),
            ("operation", new OperatorText("format")),
            ("onInvalid", new OperatorText("null"))));
        Assert.Empty(Assert.IsType<OperatorTextList>(omittedInvalidDate["texts"]).Values);

        var calculate = await Execute(executors["operator.transform.calculate"], Inputs(
            ("expression", new OperatorText("if(price > 10, round(price * 2, 0), sum(quantity))")),
            ("parameters", new OperatorObject(new Dictionary<string, OperatorValue>(StringComparer.Ordinal)
            {
                ["price"] = new OperatorTextList(["10", "20"]),
                ["quantity"] = new OperatorList([new OperatorNumber(2), new OperatorNumber(3)])
            }.ToImmutableDictionary(StringComparer.Ordinal)))));
        Assert.Equal(
            new OperatorValue[] { new OperatorNumber(5), new OperatorNumber(40) },
            Assert.IsType<OperatorList>(calculate["numbers"]).Values);

        var emptyCalculation = await Execute(executors["operator.transform.calculate"], Inputs(
            ("expression", new OperatorText("amount + 1")),
            ("parameters", new OperatorObject(new Dictionary<string, OperatorValue>(StringComparer.Ordinal)
            {
                ["amount"] = new OperatorTextList([])
            }.ToImmutableDictionary(StringComparer.Ordinal)))));
        Assert.Empty(Assert.IsType<OperatorList>(emptyCalculation["numbers"]).Values);

        var calculationText = await Execute(executors["operator.transform.calculate"], Inputs(
            ("expression", new OperatorText("round(amount / 3, 2)")),
            ("variables", new OperatorTextList(["amount=1"])),
            ("output", new OperatorText("text"))));
        Assert.Equal(new OperatorText("0.33"), calculationText["text"]);
    }

    [Fact]
    public async Task DateTimeAndCalculateTransformersAreDeterministicAndBounded()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll().ToDictionary(item => item.Capability.Reference.Key);
        var date = DateTimeOffset.Parse("2024-01-31T12:00:00+00:00");
        var added = await Execute(executors["operator.transform.datetime.add"], Inputs(
            ("value", new OperatorDateTime(date)),
            ("amount", new OperatorNumber(1)),
            ("unit", new OperatorText("months"))));
        Assert.Equal(date.AddMonths(1), Assert.IsType<OperatorDateTime>(added["result"]).Value);

        var formatted = await Execute(executors["operator.transform.datetime.format"], Inputs(
            ("value", new OperatorDateTime(date)),
            ("format", new OperatorText("yyyy-MM-dd"))));
        Assert.Equal(new OperatorText("2024-01-31"), formatted["result"]);

        var dateAdded = await Execute(executors["operator.transform.date.add"], Inputs(
            ("value", new OperatorDate(DateOnly.Parse("2024-02-28"))),
            ("amount", new OperatorNumber(1)),
            ("unit", new OperatorText("days"))));
        Assert.Equal(new OperatorDate(DateOnly.Parse("2024-02-29")), dateAdded["result"]);

        var timeAdded = await Execute(executors["operator.transform.time.add"], Inputs(
            ("value", new OperatorTime(TimeOnly.Parse("23:30"))),
            ("amount", new OperatorNumber(2)),
            ("unit", new OperatorText("hours"))));
        Assert.Equal(new OperatorTime(TimeOnly.Parse("01:30")), timeAdded["result"]);

        var calculated = await Execute(executors["operator.transform.calculate"], Inputs(
            ("expression", new OperatorText("(price * quantity - discount) / 2")),
            ("variables", new OperatorTextList(["price=12", "quantity=4", "discount=8"]))));
        Assert.Equal(new OperatorNumber(20), calculated["result"]);

        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(executors["operator.transform.calculate"],
            Inputs(("expression", new OperatorText("1 / 0")))));
        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(executors["operator.transform.calculate"],
            Inputs(("expression", new OperatorText("System.IO.File.Delete('x')")))));
    }

    [Theory]
    [InlineData("operator.transform.calculate")]
    [InlineData("operator.transform.calculate.execution")]
    public async Task CalculateObservesCancellationBeforeParsing(string capability)
    {
        var executor = OperatorBuiltInNodeExecutors.CreateAll()
            .Single(item => item.Capability.Reference.Key == capability);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute(executor,
            Inputs(("expression", new OperatorText("invalid("))), cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task CalculateExpandsMultipleListsInParameterOrder()
    {
        var executor = OperatorBuiltInNodeExecutors.CreateAll()
            .Single(item => item.Capability.Reference.Key == "operator.transform.calculate");
        var result = await Execute(executor, Inputs(
            ("expression", new OperatorText("a * 10 + b")),
            ("parameters", new OperatorObject(Inputs(
                ("b", new OperatorList([new OperatorNumber(3), new OperatorNumber(4)])),
                ("a", new OperatorTextList(["1", "2"])))))));
        Assert.Equal(new OperatorValue[]
        {
            new OperatorNumber(13), new OperatorNumber(14), new OperatorNumber(23), new OperatorNumber(24)
        }, Assert.IsType<OperatorList>(result["numbers"]).Values);
    }

    [Fact]
    public async Task RegexTimeoutAndCancellationAreNotReportedAsSuccessfulOutputs()
    {
        var regex = OperatorBuiltInNodeExecutors.CreateAll().Single(item => item.Capability.Reference.Key == "operator.transform.regex-filter");
        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(regex, Inputs(
            ("values", new OperatorTextList([new string('a', 100) + "!"])),
            ("pattern", new OperatorText("^(a+)+$")))));

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute(
            OperatorBuiltInNodeExecutors.CreateAll().Single(item => item.Capability.Reference.Key == "operator.generator.uuid"),
            cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task ExecutionLimitsCanBeOverriddenWithoutChangingNodeContracts()
    {
        var configuration = new OperatorBuiltInNodeConfiguration
        {
            DefaultRandomTextLength = 2,
            MaximumRandomTextLength = 2,
            DefaultGeneratorCount = 1,
            MaximumGeneratorItems = 2
        };
        var random = OperatorBuiltInNodeExecutors.CreateAll(configuration: configuration)
            .Single(item => item.Capability.Reference.Key == "operator.generator.random-text");
        var output = await Execute(random);
        Assert.Equal(2, Assert.IsType<OperatorText>(output["result"]).Value.Length);
        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(random,
            Inputs(("length", new OperatorNumber(3)))));
        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(random,
            Inputs(("count", new OperatorNumber(3)))));
    }

    private static async Task<ImmutableDictionary<string, OperatorValue>> Execute(
        IOperatorNodeExecutor executor,
        Option<ImmutableDictionary<string, OperatorValue>> inputs = default,
        Option<Guid> nodeId = default,
        Option<DateTimeOffset> clock = default,
        CancellationToken cancellationToken = default)
    {
        var id = nodeId.GetOrElse(Guid.NewGuid());
        var execution = new OperatorNodeExecution(
            new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test",
                clock.GetOrElse(DateTimeOffset.UtcNow)),
            inputs.GetOrElse(ImmutableDictionary<string, OperatorValue>.Empty),
            Guid.NewGuid().ToString("N"));
        var result = await executor.ExecuteAsync(execution, cancellationToken);
        return result.Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)),
            value => value);
    }

    private static ImmutableDictionary<string, OperatorValue> Inputs(params (string Name, OperatorValue Value)[] values) =>
        values.ToImmutableDictionary(value => value.Name, value => value.Value, StringComparer.Ordinal);

    private sealed class SecretResolver(byte[] value) : IOperatorSecretStore
    {
        public ValueTask<Option<ReadOnlyMemory<byte>>> ReadAsync(
            OperatorSecretReference reference,
            OperatorRunContext context,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<Option<ReadOnlyMemory<byte>>>(Some<ReadOnlyMemory<byte>>(value));
        }
    }
}
