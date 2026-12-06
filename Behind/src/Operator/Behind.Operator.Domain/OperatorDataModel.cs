using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public sealed record OperatorDataField(string Name, OperatorDataType Type, bool Required, bool Identifier);

public sealed record OperatorDataModel(
    VersionedKey<Guid> Id,
    string Name,
    ImmutableArray<OperatorDataField> Fields)
{
    public Validation<OperatorDataModel> Validate()
    {
        if (Id is null || Id.Key == Guid.Empty || Id.Version < 1 || string.IsNullOrWhiteSpace(Name)
            || Fields.IsDefaultOrEmpty || Fields.Any(field => field is null || string.IsNullOrWhiteSpace(field.Name)
                || !Enum.IsDefined(field.Type) || field.Identifier && !field.Required)
            || Fields.Select(field => field.Name).Distinct(StringComparer.Ordinal).Count() != Fields.Length
            || !Fields.Any(field => field.Identifier))
        {
            return Invalid<OperatorDataModel>(Error("operator.data.invalidModel"));
        }
        return this;
    }

    public Validation<OperatorDataFingerprints> Fingerprint(
        ImmutableDictionary<string, OperatorValue> values,
        ReadOnlyMemory<byte> key)
    {
        if (!Validate().IsValid || values is null)
        {
            return Invalid<OperatorDataFingerprints>(Error("operator.data.invalidModel"));
        }
        if (key.Length < 32)
        {
            return Invalid<OperatorDataFingerprints>(Error("operator.data.invalidFingerprintKey"));
        }

        if (values.Any(value => !Fields.Any(field => field.Name == value.Key)
                || value.Value is null || !OperatorGraphValidationExtensions.IsValidValue(value.Value))
            || Fields.Any(field => values.TryGetValue(field.Name, out var value)
                ? value.Type != field.Type : field.Required))
        {
            return Invalid<OperatorDataFingerprints>(Error("operator.data.invalidValues"));
        }

        var fields = Fields.OrderBy(field => field.Name, StringComparer.Ordinal).ToImmutableArray();
        return new OperatorDataFingerprints(
            Hash("identity", fields.Where(field => field.Identifier), values, key),
            Hash("data", fields.Where(field => values.ContainsKey(field.Name)), values, key));
    }

    public Validation<string> FingerprintIdentity(
        ImmutableDictionary<string, OperatorValue> identifiers, ReadOnlyMemory<byte> key)
    {
        if (key.Length < 32)
        {
            return Invalid<string>(Error("operator.data.invalidFingerprintKey"));
        }
        if (!ValidateIdentifiers(identifiers).IsValid)
        {
            return Invalid<string>(Error("operator.data.invalidValues"));
        }
        var fields = Fields.Where(field => field.Identifier).OrderBy(field => field.Name, StringComparer.Ordinal);
        return Hash("identity", fields, identifiers, key);
    }

    public Validation<ImmutableDictionary<string, OperatorValue>> ValidateIdentifiers(
        ImmutableDictionary<string, OperatorValue> identifiers)
    {
        if (!Validate().IsValid || identifiers is null)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.data.invalidModel"));
        }
        var fields = Fields.Where(field => field.Identifier).ToImmutableArray();
        if (identifiers.Count != fields.Length || fields.Any(field =>
                !identifiers.TryGetValue(field.Name, out var value) || value is null || value.Type != field.Type
                || !OperatorGraphValidationExtensions.IsValidValue(value)))
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.data.invalidValues"));
        }
        return identifiers;
    }

    private string Hash(
        string purpose,
        IEnumerable<OperatorDataField> fields,
        ImmutableDictionary<string, OperatorValue> values,
        ReadOnlyMemory<byte> key)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(purpose);
            writer.WriteStringValue(Id.Key);
            foreach (var field in fields)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(field.Name);
                writer.WriteStringValue(field.Type.ToString());
                if (values.TryGetValue(field.Name, out var value))
                {
                    WriteValue(writer, value);
                }
                else
                {
                    writer.WriteNullValue();
                }
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }
        var data = buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length));
        try
        {
            return Convert.ToHexString(HMACSHA256.HashData(key.Span, data));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    private static void WriteValue(Utf8JsonWriter writer, OperatorValue value)
    {
        writer.WriteStartArray();
        writer.WriteStringValue(value.Type.ToString());
        switch (value)
        {
            case OperatorText text:
                writer.WriteStringValue(text.Value);
                break;
            case OperatorTextList list:
                writer.WriteStartArray();
                foreach (var item in list.Values)
                {
                    writer.WriteStringValue(item);
                }
                writer.WriteEndArray();
                break;
            case OperatorSecretReference secret:
                writer.WriteStringValue(secret.Provider);
                writer.WriteStringValue(secret.Key);
                break;
            case OperatorNumber number:
                writer.WriteRawValue(number.Value.ToString("G29", CultureInfo.InvariantCulture));
                break;
            case OperatorBoolean boolean:
                writer.WriteBooleanValue(boolean.Value);
                break;
            case OperatorDate date:
                writer.WriteStringValue(date.Value.ToString("O", CultureInfo.InvariantCulture));
                break;
            case OperatorTime time:
                writer.WriteStringValue(time.Value.ToString("O", CultureInfo.InvariantCulture));
                break;
            case OperatorDateTime dateTime:
                writer.WriteStringValue(dateTime.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                break;
            case OperatorList list:
                writer.WriteStartArray();
                foreach (var item in list.Values)
                {
                    WriteValue(writer, item);
                }
                writer.WriteEndArray();
                break;
            case OperatorObject item:
                writer.WriteStartObject();
                foreach (var field in item.Values.OrderBy(field => field.Key, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(field.Key);
                    WriteValue(writer, field.Value);
                }
                writer.WriteEndObject();
                break;
            default:
                throw new InvalidOperationException("Unsupported Operator value.");
        }
        writer.WriteEndArray();
    }
}

public sealed record OperatorDataFingerprints(
    [property: Sensible] string Identity,
    [property: Sensible] string Data)
{
    public override string ToString() => nameof(OperatorDataFingerprints);
}
