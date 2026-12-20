using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Core.Database.Converters;
using Behind.Core.Database.DataTransferObjects;

namespace Behind.Core.Database.Converters;

public sealed class ScheduleParticipantsJsonConverter : JsonConverter<ScheduleParticipants>
{
    public override ScheduleParticipants Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);

        try
        {
            return ScheduleParticipantsExtensions.ParseScheduleParticipants(document.RootElement.GetRawText().ToOption());
        }
        catch (FormatException exception)
        {
            throw new JsonException(exception.Message, exception);
        }
    }

    public override void Write(Utf8JsonWriter writer, ScheduleParticipants value, JsonSerializerOptions options)
    {
        using var document = JsonDocument.Parse(value.ToJson());
        document.RootElement.WriteTo(writer);
    }
}
