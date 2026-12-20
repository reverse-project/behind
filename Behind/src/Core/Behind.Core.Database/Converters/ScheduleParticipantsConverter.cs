using Behind.Common;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Behind.Core.Database.Converters;

public sealed class ScheduleParticipantsConverter() : ValueConverter<ScheduleParticipants, string>(
    participants => participants.ToJson(),
    json => ScheduleParticipantsExtensions.ParseScheduleParticipants(json.ToOption()));
