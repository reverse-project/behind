using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.WebApi.Security;
using Behind.Operator.Common;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorPayloadProtectionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"behind-operator-protection-{Guid.NewGuid():N}");

    [Fact]
    public void MissingCertificateConfigurationFailsClosedEvenWithDefaultDataProtection()
    {
        var services = new ServiceCollection();
        services.AddDataProtection();
        using var provider = services.BuildServiceProvider();
        var protection = new OperatorPayloadProtection(provider);
        var id = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        Assert.Throws<InvalidOperationException>(() =>
            protection.Protect(OperatorProtectedPayloadKind.Run, id, id, [1]));
        Assert.Throws<InvalidOperationException>(() =>
            protection.Unprotect(OperatorProtectedPayloadKind.Run, id, id, [1]));
    }

    [Fact]
    public async Task OperatorRegistrationDoesNotRequireOrInventAnEncryptionKey()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.AddOperator();
        await using var application = builder.Build();
        var protection = application.Services.GetRequiredService<OperatorPayloadProtection>();
        var id = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        Assert.Throws<InvalidOperationException>(() =>
            protection.Protect(OperatorProtectedPayloadKind.Run, id, id, [1]));
        var snapshots = application.Services.GetRequiredService<OperatorRunSnapshotProtection>();
        Assert.Throws<InvalidOperationException>(() => snapshots.Protect(Run()));
    }

    [Fact]
    public void RunSnapshotsPreserveDataAndRejectPlaintextOrWrongBindings()
    {
        var run = Run();
        string snapshot;
        using (var first = Provider("OperatorProtectionTests"))
        {
            var snapshots = new OperatorRunSnapshotProtection(new OperatorPayloadProtection(first));
            snapshot = snapshots.Protect(run);
            Assert.StartsWith("operator-run:v1:", snapshot);
            Assert.True(JsonSchemas.IsValid("operator-run-storage-1.0.0", System.Text.Json.Nodes.JsonValue.Create(snapshot)));
            Assert.DoesNotContain("private result", snapshot);
            Assert.DoesNotContain("classified item", snapshot);
        }
        using var second = Provider("OperatorProtectionTests");
        var reader = new OperatorRunSnapshotProtection(new OperatorPayloadProtection(second));
        var restored = reader.Unprotect(snapshot, run.Id, run.GraphId);
        Assert.Equal(OperatorRunValueConverter.Serialize(run), OperatorRunValueConverter.Serialize(restored));
        Assert.Throws<InvalidDataException>(() =>
            reader.Unprotect("operator-run:v2:" + snapshot["operator-run:v1:".Length..], run.Id, run.GraphId));
        var oldProtector = second.GetRequiredService<IDataProtectionProvider>().CreateProtector(
            "Behind.Operator.ProtectedPayload.v1", "run", run.Id.Key.ToString("D"),
            run.Id.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), run.GraphId.Key.ToString("D"),
            run.GraphId.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var oldSnapshot = "operator-run:v1:" + Convert.ToBase64String(oldProtector.Protect(
            Encoding.UTF8.GetBytes(OperatorRunValueConverter.Serialize(run))));
        Assert.ThrowsAny<CryptographicException>(() => reader.Read(oldSnapshot, run.Id, run.GraphId));
        Assert.ThrowsAny<CryptographicException>(() =>
            reader.Unprotect(snapshot, run.Id with { Version = 2 }, run.GraphId));
        Assert.ThrowsAny<CryptographicException>(() =>
            reader.Unprotect(snapshot, run.Id, run.GraphId with { Version = 2 }));
        Assert.Throws<InvalidDataException>(() =>
            reader.Unprotect(OperatorRunValueConverter.Serialize(run), run.Id, run.GraphId));
        Assert.Throws<InvalidDataException>(() => reader.Read(OperatorRunValueConverter.Serialize(run), run.Id, run.GraphId));
        Assert.Throws<InvalidDataException>(() =>
            reader.Unprotect("operator-run:v1:not-base64!", run.Id, run.GraphId));
        var tampered = snapshot[..^2] + "!!";
        Assert.Throws<InvalidDataException>(() => reader.Unprotect(tampered, run.Id, run.GraphId));
        var otherRun = run with { Id = new VersionedKey<Guid>(Guid.NewGuid(), 1) };
        var bytes = Encoding.UTF8.GetBytes(OperatorRunValueConverter.Serialize(otherRun));
        try
        {
            var ciphertext = new OperatorPayloadProtection(second).Protect(
                OperatorProtectedPayloadKind.Run, run.Id, run.GraphId, bytes);
            Assert.Throws<InvalidDataException>(() =>
                reader.Unprotect("operator-run:v1:" + Convert.ToBase64String(ciphertext), run.Id, run.GraphId));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    [Fact]
    public void PayloadSurvivesRestartButCannotBeMovedOrTamperedWith()
    {
        var id = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        var scope = new VersionedKey<Guid>(Guid.NewGuid(), 3);
        var plaintext = Encoding.UTF8.GetBytes("private output and classification");
        byte[] ciphertext;
        using (var first = Provider("OperatorProtectionTests"))
        {
            var protection = new OperatorPayloadProtection(first);
            ciphertext = protection.Protect(OperatorProtectedPayloadKind.Run, id, scope, plaintext);
            Assert.DoesNotContain("private output", Encoding.UTF8.GetString(ciphertext));
            Assert.Equal(plaintext, protection.Unprotect(OperatorProtectedPayloadKind.Run, id, scope, ciphertext));
            Assert.NotEqual(ciphertext, protection.Protect(OperatorProtectedPayloadKind.Run, id, scope, plaintext));
        }

        using var second = Provider("OperatorProtectionTests");
        var reader = new OperatorPayloadProtection(second);
        Assert.Equal(plaintext, reader.Unprotect(OperatorProtectedPayloadKind.Run, id, scope, ciphertext));
        Assert.ThrowsAny<CryptographicException>(() =>
            reader.Unprotect(OperatorProtectedPayloadKind.DataRecord, id, scope, ciphertext));
        Assert.ThrowsAny<CryptographicException>(() =>
            reader.Unprotect(OperatorProtectedPayloadKind.Run, id with { Version = 2 }, scope, ciphertext));
        Assert.ThrowsAny<CryptographicException>(() =>
            reader.Unprotect(OperatorProtectedPayloadKind.Run, new VersionedKey<Guid>(Guid.NewGuid(), 1), scope, ciphertext));
        Assert.ThrowsAny<CryptographicException>(() =>
            reader.Unprotect(OperatorProtectedPayloadKind.Run, id, scope with { Version = 4 }, ciphertext));
        var changed = ciphertext.ToArray();
        changed[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() =>
            reader.Unprotect(OperatorProtectedPayloadKind.Run, id, scope, changed));
        using var differentApplication = Provider("DifferentApplication");
        Assert.ThrowsAny<CryptographicException>(() => new OperatorPayloadProtection(differentApplication)
            .Unprotect(OperatorProtectedPayloadKind.Run, id, scope, ciphertext));
        var keys = Directory.GetFiles(Path.Combine(_root, "keys"), "*.xml").Select(File.ReadAllText);
        Assert.NotEmpty(keys);
        Assert.All(keys, key =>
        {
            Assert.Contains("EncryptedData", key);
            Assert.DoesNotContain("<masterKey", key);
        });
    }

    [Fact]
    public void MissingKeyRingDoesNotRecoverOldCiphertext()
    {
        var id = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        byte[] ciphertext;
        using (var first = Provider("OperatorProtectionTests"))
        {
            ciphertext = new OperatorPayloadProtection(first)
                .Protect(OperatorProtectedPayloadKind.FingerprintKey, id, id, [4, 5, 6]);
        }
        Directory.Delete(Path.Combine(_root, "keys"), recursive: true);
        using var second = Provider("OperatorProtectionTests");
        Assert.ThrowsAny<CryptographicException>(() => new OperatorPayloadProtection(second)
            .Unprotect(OperatorProtectedPayloadKind.FingerprintKey, id, id, ciphertext));
    }

    [Fact]
    public void InvalidBindingsAreRejected()
    {
        using var provider = Provider("OperatorProtectionTests");
        var protection = new OperatorPayloadProtection(provider);
        var valid = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        Assert.Throws<ArgumentException>(() =>
            protection.Protect((OperatorProtectedPayloadKind)99, valid, valid, [1]));
        Assert.Throws<ArgumentException>(() =>
            protection.Protect(OperatorProtectedPayloadKind.DataRecord, new VersionedKey<Guid>(Guid.Empty, 1), valid, [1]));
        Assert.Throws<ArgumentException>(() =>
            protection.Protect(OperatorProtectedPayloadKind.DataRecord, valid, valid with { Version = 0 }, [1]));
    }

    [Fact]
    public void DataKeysAndValuesSurviveRestartAndRejectWrongIdentity()
    {
        var model = new VersionedKey<Guid>(Guid.NewGuid(), 2);
        var record = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        var values = ImmutableDictionary<string, OperatorValue>.Empty.Add("name", new OperatorText("private"));
        var key = RandomNumberGenerator.GetBytes(32);
        string protectedKey;
        string protectedValues;
        using (var first = Provider("OperatorProtectionTests"))
        {
            var storage = new OperatorDataProtection(new OperatorPayloadProtection(first));
            protectedKey = storage.ProtectKey(model.Key, key);
            protectedValues = storage.ProtectValues(record, model, values);
        }
        using var second = Provider("OperatorProtectionTests");
        var reader = new OperatorDataProtection(new OperatorPayloadProtection(second));
        Assert.Equal(key, reader.UnprotectKey(model.Key, protectedKey));
        Assert.Equal(values, reader.UnprotectValues(record, model, protectedValues));
        Assert.ThrowsAny<CryptographicException>(() => reader.UnprotectKey(Guid.NewGuid(), protectedKey));
        Assert.ThrowsAny<CryptographicException>(() => reader.UnprotectValues(record, model with { Version = 1 }, protectedValues));
        Assert.Throws<InvalidDataException>(() => reader.UnprotectValues(record, model, "plaintext"));
        CryptographicOperations.ZeroMemory(key);
    }

    private ServiceProvider Provider(string application)
    {
        var services = new ServiceCollection();
        services.AddCertificateProtectedDataProtection(application, Path.Combine(_root, "keys"),
            Path.Combine(_root, "certificate.pfx"), "test-password");
        return services.BuildServiceProvider();
    }

    private static OperatorRun Run()
    {
        var node = Guid.NewGuid();
        return new OperatorRun(
            new VersionedKey<Guid>(Guid.NewGuid(), 1),
            new VersionedKey<Guid>(Guid.NewGuid(), 1),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test-run", DateTimeOffset.UtcNow),
            OperatorStage.Classification,
            OperatorRunStatus.Succeeded,
            true,
            [new OperatorNodeOutcome(node, OperatorStage.Execution, OperatorNodeStatus.Succeeded,
                ImmutableDictionary<string, OperatorValue>.Empty.Add("result", new OperatorText("private result")), None)
                { Inputs = ImmutableDictionary<string, OperatorValue>.Empty.Add("value", new OperatorText("private input")) }],
            Some(new OperatorClassificationReport(
                [new OperatorClassifiedItem("classified item", OperatorClassificationStatus.Passed, "matched")], [])),
            None)
        {
            Inputs = ImmutableDictionary<string, OperatorValue>.Empty.Add("input", new OperatorText("private input")),
            Outputs = ImmutableDictionary<string, OperatorValue>.Empty.Add("output", new OperatorText("private result"))
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
