using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Behind.Operator.Snowflake;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.WebApi;

public sealed record OperatorSecretItem(Guid Id, string Name, long Version, string Kind, string? PublicKey,
    IReadOnlyList<OperatorSecretOwner> Owners);
public sealed record OperatorConnectionItem(
    Guid Id, string Name, string Provider, string Account, string User, string Warehouse,
    string Database, string Schema, string Role, string Authentication, Guid? SecretId, Guid? PassphraseSecretId);

public sealed record OperatorSecretInput(string Name, [property: Sensible] string? Value, string Kind = "secret",
    bool Generate = false, [property: Sensible] string? Passphrase = null, IReadOnlyList<OperatorSecretOwner>? Owners = null)
{
    public override string ToString() => nameof(OperatorSecretInput);
}

public sealed record OperatorSecretUpdate(long ExpectedVersion, [property: Sensible] string? Value,
    bool Generate, [property: Sensible] string? Passphrase, IReadOnlyList<OperatorSecretOwner> Owners)
{
    public override string ToString() => nameof(OperatorSecretUpdate);
}

public enum OperatorSecretUpdateStatus { Saved, Invalid, NotFound, Forbidden, Conflict }
public sealed record OperatorSecretUpdateResult(OperatorSecretUpdateStatus Status, OperatorSecretItem? Item = null);

public sealed record OperatorConnectionInput(
    string Name, string Account, string User, string Warehouse, string Database, string Schema,
    string Role, string Authentication, Guid? SecretId, Guid? PassphraseSecretId = null);

public sealed class OperatorConnectionManagement(
    IOperatorContext context, OperatorPayloadProtection protection, OperatorEntityCommands entities, OperatorSecretAccess access)
{
    public async Task<IReadOnlyList<OperatorSecretItem>> Secrets(Guid? userId, CancellationToken cancellationToken)
    {
        var secrets = await context.Context.Set<OperatorSecretRecord>().AsNoTracking()
            .OrderBy(item => item.Name).ToListAsync(cancellationToken);
        var ids = secrets.Select(item => item.Id).ToArray();
        var revisions = await context.InDeletionState(context.OperatorEntities, DeletionState.Active)
            .Where(entity => ids.Contains(EF.Property<Guid>(entity, "Key")))
            .AsNoTracking().ToListAsync(cancellationToken);
        var active = await context.Context.ActiveVersionsAsync(OperatorEntityCommands.ActiveEntityType,
            ids.Select(id => id.ToString()).ToArray(), cancellationToken);
        var documents = revisions.GroupBy(record => record.Id.Key).Select(group =>
            active.TryGetValue(group.Key.ToString(), out var version)
                ? group.SingleOrDefault(record => record.Id.Version == version)
                : group.MaxBy(record => record.Id.Version))
            .Where(record => record is not null && IsSecretFixture(record.Document, record.Id.Key))
            .ToDictionary(record => record!.Id.Key, record => record!.Document);
        var result = new List<OperatorSecretItem>();
        foreach (var secret in secrets)
        {
            if (documents.TryGetValue(secret.Id, out var document) && await access.CanAccess(secret, userId, cancellationToken))
            {
                var owners = JsonSerializer.Deserialize<OperatorSecretOwner[]>(secret.OwnersJson)
                    ?? throw new JsonException("Invalid secret fixture owners.");
                result.Add(new OperatorSecretItem(secret.Id, document.Name, secret.Version, secret.Kind, secret.PublicKey, owners));
            }
        }
        return result;
    }

    public async Task<IReadOnlyList<OperatorConnectionItem>> Connections(CancellationToken cancellationToken) =>
        await context.Context.Set<OperatorConnectionRecord>().AsNoTracking().OrderBy(item => item.Name)
            .Select(item => new OperatorConnectionItem(item.Id, item.Name, item.Provider, item.Account, item.User,
                item.Warehouse, item.Database, item.Schema, item.Role, item.Authentication, item.SecretId, item.PassphraseSecretId))
            .ToListAsync(cancellationToken);

    public async Task<OperatorSecretItem?> CreateSecret(OperatorSecretInput input, CancellationToken cancellationToken)
    {
        if (input is null || string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 256
            || input.Kind is not ("secret" or "rsa") || input.Value?.Length > 65536
            || input.Passphrase?.Length > 65536 || input.Kind == "secret" &&
                (input.Generate || input.Passphrase is not null || string.IsNullOrWhiteSpace(input.Value))
            || input.Kind == "rsa" && (input.Generate ? input.Value is not null || input.Passphrase is not null : string.IsNullOrWhiteSpace(input.Value))
            || !await access.ValidateOwners(input.Owners ?? [], cancellationToken))
        {
            return null;
        }
        var owners = input.Owners ?? [];
        var id = Guid.NewGuid();
        var key = new VersionedKey<Guid>(id, 1);
        var credential = PrepareCredential(id, input.Kind, input.Value, input.Generate, input.Passphrase);
        if (credential is null) { return null; }
        await using var transaction = await context.Context.Database.BeginTransactionAsync(cancellationToken);
        context.Context.Set<OperatorSecretRecord>().Add(new OperatorSecretRecord(
            id, input.Name.Trim(), credential.Value.Value, input.Kind, credential.Value.PublicKey, JsonSerializer.Serialize(owners), 1));
        await context.Context.SaveChangesAsync(cancellationToken);
        var fixture = new OperatorEntityDocument(key, input.Name.Trim(),
            new OperatorFixtureDefinition(new OperatorSecretReference("operator", id.ToString("D"))));
        var result = await entities.Save(fixture, 0, cancellationToken);
        if (result is not VersionedSaveResult.Saved)
        {
            throw new InvalidOperationException("The secret fixture could not be saved.");
        }
        await transaction.CommitAsync(cancellationToken);
        return new OperatorSecretItem(id, input.Name.Trim(), 1, input.Kind, credential.Value.PublicKey, owners);
    }

    public async Task<OperatorSecretUpdateResult> UpdateSecret(
        Guid id, OperatorSecretUpdate input, Guid? userId, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || input is null || input.ExpectedVersion is < 1 or long.MaxValue ||
            input.Owners is null || !await access.ValidateOwners(input.Owners, cancellationToken))
        {
            return new(OperatorSecretUpdateStatus.Invalid);
        }
        var fixture = await entities.ResolveActive(id, cancellationToken);
        if (!fixture.Match(() => false, document => IsSecretFixture(document, id)))
        {
            return new(OperatorSecretUpdateStatus.NotFound);
        }
        var secret = await context.Context.Set<OperatorSecretRecord>()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (secret is null) { return new(OperatorSecretUpdateStatus.NotFound); }
        if (!await access.CanAccess(secret, userId, cancellationToken)) { return new(OperatorSecretUpdateStatus.Forbidden); }
        if (secret.Version != input.ExpectedVersion) { return new(OperatorSecretUpdateStatus.Conflict); }
        var credential = input.Value is null && !input.Generate && input.Passphrase is null
            ? (secret.ProtectedValue, secret.PublicKey)
            : PrepareCredential(id, secret.Kind, input.Value, input.Generate, input.Passphrase);
        if (credential is null) { return new(OperatorSecretUpdateStatus.Invalid); }
        var updated = secret with
        {
            ProtectedValue = credential.Value.Item1, PublicKey = credential.Value.Item2,
            OwnersJson = JsonSerializer.Serialize(input.Owners), Version = secret.Version + 1
        };
        context.Context.Entry(secret).CurrentValues.SetValues(updated);
        try
        {
            await context.Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.Context.ChangeTracker.Clear();
            return new(OperatorSecretUpdateStatus.Conflict);
        }
        var name = fixture.Match(() => throw new InvalidOperationException(), document => document.Name);
        return new(OperatorSecretUpdateStatus.Saved,
            new OperatorSecretItem(id, name, updated.Version, updated.Kind, updated.PublicKey, input.Owners));
    }

    private (string Value, string? PublicKey)? PrepareCredential(
        Guid id, string kind, string? value, bool generate, string? passphrase)
    {
        if (kind is not ("secret" or "rsa") || value?.Length > 65536 || passphrase?.Length > 65536 ||
            kind == "secret" && (generate || passphrase is not null || string.IsNullOrWhiteSpace(value)) ||
            kind == "rsa" && (generate ? value is not null || passphrase is not null : string.IsNullOrWhiteSpace(value)))
        {
            return null;
        }
        string? publicKey = null;
        if (kind == "rsa")
        {
            try
            {
                using var rsa = generate ? OperatorRsaFixtureKey.Generate() : OperatorRsaFixtureKey.Import(value!, passphrase);
                publicKey = rsa.PublicKey();
                value = rsa.PrivateKey();
            }
            catch (Exception error) when (error is ArgumentException or CryptographicException or FormatException)
            {
                return null;
            }
        }
        var bytes = Encoding.UTF8.GetBytes(value!);
        try
        {
            var key = new VersionedKey<Guid>(id, 1);
            return (Convert.ToBase64String(protection.Protect(OperatorProtectedPayloadKind.Secret, key, key, bytes)), publicKey);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public async Task<OperatorConnectionItem?> SaveConnection(
        Guid id, OperatorConnectionInput input, Guid? userId, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || input is null || string.IsNullOrWhiteSpace(input.Name)
            || input.Name.Length > 256
            || !Enum.TryParse<SnowflakeAuthentication>(input.Authentication, false, out var authentication)
            || !Enum.IsDefined(authentication)
            || authentication.ToString() != input.Authentication
            || string.IsNullOrWhiteSpace(input.Account) || string.IsNullOrWhiteSpace(input.User)
            || string.IsNullOrWhiteSpace(input.Role)
            || new[] { input.Account, input.User, input.Warehouse, input.Database, input.Schema, input.Role }
                .Any(value => value is null || value.Length > 255 || value.Any(char.IsControl))
            || (authentication == SnowflakeAuthentication.ExternalBrowser
                ? input.SecretId is not null
                : input.SecretId is not { } secretId || secretId == Guid.Empty
                    || !await IsActiveSecret(secretId, userId, cancellationToken))
            || input.PassphraseSecretId is not null && (authentication != SnowflakeAuthentication.KeyPair
                || !await IsActiveSecret(input.PassphraseSecretId.Value, userId, cancellationToken)))
        {
            return null;
        }
        try
        {
            _ = new SnowflakeConnectionOptions(input.Account, input.User,
                string.IsNullOrWhiteSpace(input.Warehouse) ? null : input.Warehouse, input.Role,
                SnowflakeCredential.PersonalAccessToken("validation"), 1, 1, 1, 1, 1, 1,
                input.Database, input.Schema);
        }
        catch (ArgumentException)
        {
            return null;
        }
        var existing = await context.Context.Set<OperatorConnectionRecord>()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        var record = new OperatorConnectionRecord(id, input.Name.Trim(), "snowflake", input.Account, input.User,
            input.Warehouse, input.Database, input.Schema, input.Role, authentication.ToString(), input.SecretId, input.PassphraseSecretId);
        if (existing is null)
        {
            context.Context.Set<OperatorConnectionRecord>().Add(record);
        }
        else
        {
            context.Context.Entry(existing).CurrentValues.SetValues(record);
        }
        await context.Context.SaveChangesAsync(cancellationToken);
        return new OperatorConnectionItem(record.Id, record.Name, record.Provider, record.Account, record.User,
            record.Warehouse, record.Database, record.Schema, record.Role, record.Authentication, record.SecretId, record.PassphraseSecretId);
    }

    public async Task<bool> DeleteConnection(Guid id, CancellationToken cancellationToken)
    {
        var connection = await context.Context.Set<OperatorConnectionRecord>()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (connection is null) { return false; }
        context.Context.Set<OperatorConnectionRecord>().Remove(connection);
        await context.Context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<byte[]?> ReadSecret(Guid id, Guid? userId, CancellationToken cancellationToken)
    {
        var fixture = await entities.ResolveActive(id, cancellationToken);
        if (!fixture.Match(() => false, document => IsSecretFixture(document, id)))
        {
            return null;
        }
        var secret = await FindSecret(id, cancellationToken);
        return secret is not null && await access.CanAccess(secret, userId, cancellationToken)
            ? ReadProtectedSecret(secret) : null;
    }

    public async Task<(bool Forbidden, bool Conflict, byte[]? Value)> ReadSecretVersion(
        Guid id, long version, Guid? userId, CancellationToken cancellationToken)
    {
        var fixture = await entities.ResolveActive(id, cancellationToken);
        if (!fixture.Match(() => false, document => IsSecretFixture(document, id)))
        {
            return (false, false, null);
        }
        var secret = await FindSecret(id, cancellationToken);
        if (secret is null) { return (false, false, null); }
        if (!await access.CanAccess(secret, userId, cancellationToken)) { return (true, false, null); }
        if (secret.Version != version)
        {
            return (false, true, null);
        }
        return (false, false, ReadProtectedSecret(secret));
    }

    private static bool IsSecretFixture(OperatorEntityDocument document, Guid id) =>
        document.Definition is OperatorFixtureDefinition
        {
            Value: OperatorSecretReference { Provider: "operator" } reference
        } && reference.Key == id.ToString("D");

    private async Task<bool> IsActiveSecret(Guid id, Guid? userId, CancellationToken cancellationToken)
    {
        var secret = await FindSecret(id, cancellationToken);
        return secret is not null && await access.CanAccess(secret, userId, cancellationToken)
            && (await entities.ResolveActive(id, cancellationToken)).Match(() => false, document => IsSecretFixture(document, id));
    }

    private Task<OperatorSecretRecord?> FindSecret(Guid id, CancellationToken cancellationToken) =>
        context.Context.Set<OperatorSecretRecord>().AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    private byte[] ReadProtectedSecret(OperatorSecretRecord secret)
    {
        var key = new VersionedKey<Guid>(secret.Id, 1);
        return protection.Unprotect(OperatorProtectedPayloadKind.Secret, key, key,
            Convert.FromBase64String(secret.ProtectedValue));
    }
}
