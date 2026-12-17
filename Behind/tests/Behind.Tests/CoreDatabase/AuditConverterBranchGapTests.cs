using System.Text;
using System.Text.Json;
using Behind.Core.Database.Converters;
using Behind.Core.Domain;

namespace Behind.Tests.CoreDatabase;

public sealed class AuditConverterBranchGapTests
{
    [Fact]
    public void JsonConverter_ReadAndWriteHandleSimpleAndPayloadActions()
    {
        var converter = new AuditLogEntryAuditActionJsonConverter();
        var options = new JsonSerializerOptions();

        var restoredReader = new Utf8JsonReader(Encoding.UTF8.GetBytes("\"Restored\""));
        restoredReader.Read();
        Assert.IsType<AuditLogEntry.Restored>(
            converter.Read(ref restoredReader, typeof(AuditLogEntry.AuditAction), options));

        var updatedReader = new Utf8JsonReader(Encoding.UTF8.GetBytes(
            """{"value":"Updated","differences":[{"propertyName":"Name","oldValue":"Old","newValue":"New"}]}"""));
        updatedReader.Read();
        Assert.IsType<AuditLogEntry.Updated>(
            converter.Read(ref updatedReader, typeof(AuditLogEntry.AuditAction), options));
    }

    [Fact]
    public void JsonConverter_ReadRejectsNullNumberAndUnknownObject()
    {
        var converter = new AuditLogEntryAuditActionJsonConverter();
        var options = new JsonSerializerOptions();

        Assert.Null(ReadNullable(converter, options, "null"));
        Assert.Throws<JsonException>(() => Read(converter, options, "42"));
        Assert.Throws<JsonException>(() => Read(converter, options, """{"value":"Unknown"}"""));
        Assert.Throws<JsonException>(() => Read(converter, options, "\"  \""));

        static void Read(AuditLogEntryAuditActionJsonConverter converter, JsonSerializerOptions options, string json)
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            reader.Read();
            converter.Read(ref reader, typeof(AuditLogEntry.AuditAction), options);
        }

        static AuditLogEntry.AuditAction? ReadNullable(
            AuditLogEntryAuditActionJsonConverter converter,
            JsonSerializerOptions options,
            string json)
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            reader.Read();
            return converter.Read(ref reader, typeof(AuditLogEntry.AuditAction), options);
        }
    }

    [Fact]
    public void JsonConverter_WriteUsesPlainStringAndJsonPayload()
    {
        var converter = new AuditLogEntryAuditActionJsonConverter();
        var options = new JsonSerializerOptions();

        using var simple = new MemoryStream();
        using (var writer = new Utf8JsonWriter(simple))
        {
            converter.Write(writer, new AuditLogEntry.Deleted(), options);
            writer.Flush();
        }
        Assert.Equal("\"Deleted\"", Encoding.UTF8.GetString(simple.ToArray()));

        using var payload = new MemoryStream();
        using (var writer = new Utf8JsonWriter(payload))
        {
            converter.Write(writer, new AuditLogEntry.Updated([
                new PropertyDifference("Name", "Old", "New")
            ]), options);
            writer.Flush();
        }
        using var document = JsonDocument.Parse(payload.ToArray());
        Assert.Equal("Updated", document.RootElement.GetProperty("value").GetString());
    }

    [Fact]
    public void StorageAndTypeConverters_CoverRestoredAndUnknownBranches()
    {
        Assert.Equal(nameof(AuditLogEntry.Restored),
            AuditLogEntryAuditActionJsonConverter.ToStorageValue(new AuditLogEntry.Restored()));
        Assert.IsType<AuditLogEntry.Restored>(
            AuditLogEntryAuditActionJsonConverter.FromStorageValue(nameof(AuditLogEntry.Restored)));

        Assert.Throws<JsonException>(() =>
            AuditLogEntryAuditActionJsonConverter.FromStorageValue("[]"));
        Assert.Throws<JsonException>(() =>
            AuditLogEntryAuditActionJsonConverter.FromStorageValue("{"));

        var typeConverter = new AuditLogEntryAuditActionTypeConverter();
        Assert.False(typeConverter.CanConvertFrom(typeof(int)));
        Assert.False(typeConverter.CanConvertTo(typeof(int)));
        Assert.IsType<AuditLogEntry.Restored>(
            typeConverter.ConvertFromInvariantString(nameof(AuditLogEntry.Restored)));
        Assert.Equal(nameof(AuditLogEntry.Restored),
            typeConverter.ConvertToInvariantString(new AuditLogEntry.Restored()));
    }

    [Fact]
    public void EFValueConverter_RoundTripsAuditAction()
    {
        var converter = new AuditLogEntryAuditActionConverter();
        var action = new AuditLogEntry.Updated([
            new PropertyDifference("Name", "Old", "New")
        ]);

        var stored = (string)converter.ConvertToProvider(action)!;
        var restored = Assert.IsType<AuditLogEntry.Updated>(
            converter.ConvertFromProvider(stored));
        Assert.Equal("Name", Assert.Single(restored.Differences).PropertyName);
    }
}
