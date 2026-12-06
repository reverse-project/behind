using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database.Sqlite;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Behind.Operator.Snowflake;
using Behind.Operator.WebApi;
using Behind.Tests.Helpers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorConnectionManagementTests
{
    private sealed class Monitor : IOptionsMonitor<SnowflakeOperatorConfiguration>
    {
        public SnowflakeOperatorConfiguration CurrentValue { get; } = new();
        public SnowflakeOperatorConfiguration Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<SnowflakeOperatorConfiguration, string?> listener) => null;
    }

    [Fact]
    public async Task ServiceAccountsCanOwnSecretsOnlyWhileEnabled()
    {
        using var bed = new NewsTestBed();
        await using (var seed = bed.Read())
        {
            await seed.EnsureBuiltInRolesAsync(AccessCatalog.Core);
        }
        await using var core = bed.Write();
        var principals = new ModulePrincipals(core);
        var store = new ServiceUserStore(core, TimeProvider.System);
        var service = (await store.Create("Fixture runner", CancellationToken.None))
            .Match(() => throw new InvalidOperationException(), value => value);
        var id = service.User.Id;
        var roleId = BuiltInAccess.Users.Id;
        Assert.True(await principals.ExistsAsync("user", id, CancellationToken.None));
        Assert.True(await principals.IsMemberAsync(id, roleId, CancellationToken.None));
        Assert.Contains(await principals.FindAsync("fixture", 50, CancellationToken.None), item => item.Id == id);
        Assert.True(await store.SetEnabled(id, 1, false, CancellationToken.None));
        Assert.False(await principals.ExistsAsync("user", id, CancellationToken.None));
        Assert.False(await principals.IsMemberAsync(id, roleId, CancellationToken.None));
    }

    [Fact]
    public async Task ManagedSecretsAndConnectionsPersistWithoutExposingCredentials()
    {
        await using var database = new SqliteConnection("Data Source=:memory:");
        await database.OpenAsync();
        await using var core = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(database).Options);
        await core.Database.MigrateAsync();
        var human = new HumanUser("Fixture owner", [new Email("fixture-owner@example.test")], None);
        var role = new UserRole("Fixture owners");
        core.Users.Add(human);
        core.Roles.Add(role);
        await core.SaveChangesAsync();
        var humanId = core.Entry(human).Property<Guid>("Id").CurrentValue;
        var roleId = core.Entry(role).Property<Guid>("Id").CurrentValue;
        await core.Set<Dictionary<string, object>>("UserRoles").AddAsync(new() { ["UserId"] = humanId, ["RoleId"] = roleId });
        await core.SaveChangesAsync();
        var realPrincipals = new ModulePrincipals(core);
        Assert.True(await realPrincipals.ExistsAsync("user", humanId, CancellationToken.None));
        Assert.True(await realPrincipals.ExistsAsync("role", roleId, CancellationToken.None));
        Assert.True(await realPrincipals.IsMemberAsync(humanId, roleId, CancellationToken.None));
        Assert.Contains(await realPrincipals.FindAsync("fixture", 50, CancellationToken.None), item => item.Id == roleId);
        await using var versioning = new VersioningContextSqlite(
            new DbContextOptionsBuilder<VersioningContextSqlite>().UseSqlite(database,
                provider => provider.MigrationsHistoryTable(VersioningContextSqlite.MigrationsHistoryTable)).Options);
        await versioning.Database.MigrateAsync();
        await using var migration = new OperatorContextSqlite(
            new DbContextOptionsBuilder<OperatorContextSqlite>().UseSqlite(database,
                provider => provider.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
        await migration.GetService<IMigrator>().MigrateAsync(migration.Database.GetMigrations().SkipLast(1).Last());
        Assert.False(migration.Database.HasPendingModelChanges());

        using var protection = new OperatorTestContext.TestRunStorage();
        var options = new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(database).Options;
        var cancellation = CancellationToken.None;
        var principals = Substitute.For<IModulePrincipals>();
        Guid secretId;
        var connectionId = Guid.NewGuid();
        await using (var context = new OperatorTestContext(options))
        {
            var management = new OperatorConnectionManagement(context, protection.Protection,
                new OperatorEntityCommands(context, context.RunStorage), new OperatorSecretAccess(context, principals));
            Assert.Null(await management.CreateSecret(new("", "credential"), cancellation));
            var secret = Assert.IsType<OperatorSecretItem>(
                await management.CreateSecret(new(" Snowflake credential ", "sensitive-token"), cancellation));
            secretId = secret.Id;
            var stored = await context.Set<OperatorSecretRecord>().SingleAsync();
            Assert.DoesNotContain("sensitive-token", stored.ProtectedValue);
            Assert.DoesNotContain("sensitive-token", JsonSerializer.Serialize(await management.Secrets(null, cancellation)));
            Assert.Equal(1, Assert.Single(await management.Secrets(null, cancellation)).Version);
            Assert.Equal("sensitive-token", Encoding.UTF8.GetString((await management.ReadSecret(secret.Id, null, cancellation))!));
            Assert.True((await management.ReadSecretVersion(secret.Id, 2, null, cancellation)).Conflict);

            var fixture = (await new OperatorEntityCommands(context, context.RunStorage)
                .ResolveActive(secret.Id, cancellation)).Match(
                    () => throw new InvalidOperationException("Secret fixture not found."), value => value);
            var definition = Assert.IsType<OperatorFixtureDefinition>(fixture.Definition);
            Assert.Equal(new OperatorSecretReference("operator", secret.Id.ToString("D")), definition.Value);

            var input = new OperatorConnectionInput("Warehouse", "account", "user", "warehouse", "db",
                "schema", "REPORTING_READ", "PersonalAccessToken", secret.Id);
            Assert.Null(await management.SaveConnection(Guid.NewGuid(), input with { SecretId = Guid.NewGuid() }, null, cancellation));
            Assert.Null(await management.SaveConnection(Guid.NewGuid(), input with { Authentication = "invalid" }, null, cancellation));
            Assert.Null(await management.SaveConnection(Guid.NewGuid(), input with { Authentication = "1" }, null, cancellation));
            Assert.Null(await management.SaveConnection(Guid.NewGuid(),
                input with { PassphraseSecretId = secret.Id }, null, cancellation));
            Assert.NotNull(await management.SaveConnection(connectionId, input, null, cancellation));
            Assert.NotNull(await management.SaveConnection(connectionId, input with { Database = "other" }, null, cancellation));
            await migration.Database.MigrateAsync();
            context.ChangeTracker.Clear();
            Assert.Equal(secret.Id, Assert.Single(await management.Connections(cancellation)).SecretId);
            Assert.DoesNotContain("sensitive-token", JsonSerializer.Serialize(await management.Connections(cancellation)));
            var browserId = Guid.NewGuid();
            var browser = input with { Name = "Browser", Authentication = "ExternalBrowser", SecretId = null };
            Assert.Null(await management.SaveConnection(Guid.NewGuid(), browser with { SecretId = secret.Id }, null, cancellation));
            Assert.Null(await management.SaveConnection(Guid.NewGuid(), browser with { PassphraseSecretId = secret.Id }, null, cancellation));
            Assert.Null(await management.SaveConnection(Guid.NewGuid(), input with { SecretId = null }, null, cancellation));
            Assert.Null(Assert.IsType<OperatorConnectionItem>(
                await management.SaveConnection(browserId, browser, null, cancellation)).SecretId);

            var fake = new SnowflakeOperatorIntegrationTests.FakeConnection(["VALUE"], [[42L]]);
            using var services = new ServiceCollection()
                .AddSingleton<IOperatorContext>(context)
                .AddSingleton(management)
                .BuildServiceProvider();
            var store = new OperatorSecretStore(services);
            string? browserConnectionString = null;
            var browserExecutor = new OperatorSnowflakeExecutor(services, store, new Monitor(),
                (settings, binding, resolver) => new SnowflakeOperatorIntegration(settings, binding, resolver,
                    options =>
                    {
                        browserConnectionString = options.BuildConnectionString();
                        return new SnowflakeQueryConnector(options, () =>
                            new SnowflakeOperatorIntegrationTests.FakeConnection(["VALUE"], [[42L]]));
                    }));
            var executor = new OperatorSnowflakeExecutor(services, store, new Monitor(),
                (settings, binding, resolver) => new SnowflakeOperatorIntegration(settings, binding, resolver,
                    options => new SnowflakeQueryConnector(options, () => fake)));
            var node = new OperatorNodeExecution(new OperatorNodeAddress([], Guid.NewGuid()),
                new OperatorExecutionNode(Guid.NewGuid(), "query", executor.Capability.Reference),
                new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
                ImmutableDictionary<string, OperatorValue>.Empty
                    .Add("connection", new OperatorText(connectionId.ToString()))
                    .Add("sql", new OperatorText("SELECT VALUE FROM inventory WHERE id = {{id}}"))
                    .Add("parameters", new OperatorObject(
                        ImmutableDictionary<string, OperatorValue>.Empty.Add("id", new OperatorNumber(42)))), "key");
            var result = await executor.ExecuteAsync(node, cancellation);
            Assert.True(result.IsValid);
            var output = result.Match(_ => throw new InvalidOperationException(), value => value);
            var row = Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(output["records"]).Values));
            Assert.Equal(new OperatorNumber(42), row.Values["VALUE"]);
            var query = Assert.Single(fake.Commands, command => command.CommandText.StartsWith("SELECT VALUE", StringComparison.Ordinal));
            Assert.Equal("SELECT VALUE FROM inventory WHERE id = ?", query.CommandText);
            Assert.Equal(42m, ((System.Data.Common.DbParameter)query.Parameters[0]!).Value);
            Assert.True((await browserExecutor.ExecuteAsync(node with
            {
                Inputs = node.Inputs.SetItem("connection", new OperatorText(browserId.ToString()))
            }, cancellation)).IsValid);
            Assert.Contains("externalbrowser", browserConnectionString);
            var commandCount = fake.Commands.Count;
            var unsafeQuery = await executor.ExecuteAsync(node with
            {
                Inputs = node.Inputs.SetItem("sql", new OperatorText("DELETE FROM inventory"))
            }, cancellation);
            Assert.False(unsafeQuery.IsValid);
            Assert.Equal(commandCount, fake.Commands.Count);
            using (var cancelled = new CancellationTokenSource())
            {
                await cancelled.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    executor.ExecuteAsync(node, cancelled.Token).AsTask());
            }

            var passphrase = Assert.IsType<OperatorSecretItem>(
                await management.CreateSecret(new("Passphrase", "passphrase-value"), cancellation));
            var keyPairId = Guid.NewGuid();
            Assert.NotNull(await management.SaveConnection(keyPairId, input with
            {
                Authentication = "KeyPair", PassphraseSecretId = passphrase.Id
            }, null, cancellation));
            string? connectionString = null;
            var keyExecutor = new OperatorSnowflakeExecutor(services, store, new Monitor(),
                (settings, binding, resolver) => new SnowflakeOperatorIntegration(settings, binding, resolver,
                    options =>
                    {
                        connectionString = options.BuildConnectionString();
                        return new SnowflakeQueryConnector(options, () =>
                            new SnowflakeOperatorIntegrationTests.FakeConnection(["VALUE"], [[42L]]));
                    }));
            Assert.True((await keyExecutor.ExecuteAsync(node with
            {
                Inputs = node.Inputs.SetItem("connection", new OperatorText(keyPairId.ToString()))
            }, cancellation)).IsValid);
            Assert.Contains("passphrase-value", connectionString);
            var invalid = await executor.ExecuteAsync(node with
            {
                Inputs = node.Inputs.SetItem("connection", new OperatorText(Guid.NewGuid().ToString()))
            }, cancellation);
            Assert.False(invalid.IsValid);

            var ownerId = Guid.NewGuid();
            var otherId = Guid.NewGuid();
            var otherRoleId = Guid.NewGuid();
            principals.ExistsAsync("user", ownerId, cancellation).Returns(true);
            principals.ExistsAsync("role", otherRoleId, cancellation).Returns(true);
            principals.IsMemberAsync(otherId, otherRoleId, cancellation).Returns(true);
            var owners = new[] { new OperatorSecretOwner("user", ownerId), new OperatorSecretOwner("role", otherRoleId) };
            Assert.Null(await management.CreateSecret(new("Invalid owner", "value", Owners:
                [new OperatorSecretOwner("user", Guid.NewGuid())]), cancellation));
            var rsa = Assert.IsType<OperatorSecretItem>(await management.CreateSecret(
                new("RSA", null, "rsa", Generate: true, Owners: owners), cancellation));
            Assert.Equal("rsa", rsa.Kind);
            Assert.NotNull(rsa.PublicKey);
            Assert.DoesNotContain(await management.Secrets(null, cancellation), item => item.Id == rsa.Id);
            Assert.Contains(await management.Secrets(ownerId, cancellation), item => item.Id == rsa.Id);
            Assert.Contains(await management.Secrets(otherId, cancellation), item => item.Id == rsa.Id);
            Assert.True((await management.ReadSecretVersion(rsa.Id, 1, Guid.NewGuid(), cancellation)).Forbidden);
            Assert.False(await new OperatorSecretAccess(context, principals).CanModifyEntity(rsa.Id, Guid.NewGuid(), cancellation));
            var privateBytes = (await management.ReadSecret(rsa.Id, ownerId, cancellation))!;
            try
            {
                using var key = RSA.Create();
                key.ImportFromPem(Encoding.UTF8.GetString(privateBytes));
                Assert.Equal(2048, key.KeySize);
                Assert.Equal(rsa.PublicKey, key.ExportSubjectPublicKeyInfoPem());
                var encryptedPem = key.ExportEncryptedPkcs8PrivateKeyPem("password",
                    new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000));
                Assert.Null(await management.CreateSecret(new("Bad key", encryptedPem, "rsa", Passphrase: "wrong"), cancellation));
                var imported = Assert.IsType<OperatorSecretItem>(
                    await management.CreateSecret(new("Imported", encryptedPem, "rsa", Passphrase: "password"), cancellation));
                Assert.Equal(rsa.PublicKey, imported.PublicKey);
            }
            finally { CryptographicOperations.ZeroMemory(privateBytes); }
            Assert.True((await store.ReadAsync(new OperatorSecretReference("operator", rsa.Id.ToString("D")),
                node.Context with { IdentityId = Guid.NewGuid() }, cancellation)).IsNone());
            Assert.False((await store.ReadAsync(new OperatorSecretReference("operator", rsa.Id.ToString("D")),
                node.Context with { IdentityId = ownerId }, cancellation)).IsNone());
            Assert.Null(await management.SaveConnection(Guid.NewGuid(), input with { SecretId = rsa.Id }, Guid.NewGuid(), cancellation));
            Assert.Equal(OperatorSecretUpdateStatus.Forbidden, (await management.UpdateSecret(rsa.Id,
                new(1, null, false, null, owners), Guid.NewGuid(), cancellation)).Status);
            Assert.Equal(OperatorSecretUpdateStatus.Conflict, (await management.UpdateSecret(rsa.Id,
                new(2, null, false, null, owners), ownerId, cancellation)).Status);
            var updatedRsa = await management.UpdateSecret(rsa.Id, new(1, null, true, null, owners), ownerId, cancellation);
            Assert.Equal(OperatorSecretUpdateStatus.Saved, updatedRsa.Status);
            Assert.Equal(2, updatedRsa.Item!.Version);
            Assert.NotEqual(rsa.PublicKey, updatedRsa.Item.PublicKey);
            Assert.True((await management.ReadSecretVersion(rsa.Id, 1, ownerId, cancellation)).Conflict);
            var rotated = await management.UpdateSecret(secretId, new(1, "rotated-token", false, null, []), null, cancellation);
            Assert.Equal(OperatorSecretUpdateStatus.Saved, rotated.Status);
            Assert.Equal(2, rotated.Item!.Version);
            Assert.True((await management.ReadSecretVersion(secretId, 1, null, cancellation)).Conflict);
        }

        await using (var context = new OperatorTestContext(options))
        {
            var commands = new OperatorEntityCommands(context, context.RunStorage);
            var management = new OperatorConnectionManagement(context, protection.Protection, commands,
                new OperatorSecretAccess(context, principals));
            Assert.Equal("rotated-token", Encoding.UTF8.GetString((await management.ReadSecret(secretId, null, cancellation))!));
            var connection = Assert.Single(await management.Connections(cancellation), item => item.Id == connectionId);
            Assert.Equal(connectionId, connection.Id);
            Assert.Equal("other", connection.Database);
            Assert.Equal("schema", connection.Schema);
            var active = (await commands.ResolveActive(secretId, cancellation)).Match(
                () => throw new InvalidOperationException("Secret fixture not found."), value => value);
            var revision = active with { Id = new VersionedKey<Guid>(secretId, 2), Name = "Renamed" };
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(revision, 1, cancellation));
            Assert.Equal(2, Assert.Single(await management.Secrets(null, cancellation), item => item.Id == secretId).Version);
            Assert.True((await management.ReadSecretVersion(secretId, 1, null, cancellation)).Conflict);
            Assert.Equal("rotated-token", Encoding.UTF8.GetString((await management.ReadSecretVersion(secretId, 2, null, cancellation)).Value!));
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Activate(active.Id, cancellation));
            Assert.Equal(2, Assert.Single(await management.Secrets(null, cancellation), item => item.Id == secretId).Version);
            var nonSecret = revision with
            {
                Id = new VersionedKey<Guid>(secretId, 3),
                Definition = new OperatorFixtureDefinition(new OperatorText("not a secret"))
            };
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(nonSecret, 2, cancellation));
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Activate(nonSecret.Id, cancellation));
            Assert.DoesNotContain(await management.Secrets(null, cancellation), item => item.Id == secretId);
            Assert.Null((await management.ReadSecretVersion(secretId, 3, null, cancellation)).Value);
            Assert.Null(await management.SaveConnection(Guid.NewGuid(), new OperatorConnectionInput(
                "Warehouse", "account", "user", "", "", "", "REPORTING_READ", "Password", secretId), null, cancellation));
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Activate(active.Id, cancellation));
            Assert.True(await commands.Delete(secretId, cancellation));
            Assert.Null(await management.ReadSecret(secretId, null, cancellation));
            Assert.DoesNotContain(await management.Secrets(null, cancellation), item => item.Id == secretId);
            Assert.Equal(HardDeleteResult.Rejected, await commands.HardDelete(secretId, cancellation));
            foreach (var item in await management.Connections(cancellation))
            {
                Assert.True(await management.DeleteConnection(item.Id, cancellation));
            }
            Assert.False(await management.DeleteConnection(connectionId, cancellation));
            Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(secretId, cancellation));
            Assert.False(await context.Set<OperatorSecretRecord>().AnyAsync(item => item.Id == secretId));
        }
    }
}
