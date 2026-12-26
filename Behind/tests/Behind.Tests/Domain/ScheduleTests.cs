using System.Text.Json;
using System.ComponentModel;
using System.Globalization;
using Behind.Core.Database.Converters;
using Behind.Core.Domain.Converters;

namespace Behind.Tests.Domain;

public sealed class ScheduleTests
{
    [Fact]
    public void ParticipantIdentifiersAndEmailLengthAreValidated()
    {
        Assert.Equal(Some(RoleId), new ScheduleParticipant(ScheduleParticipantKind.Role, RoleId.ToString()).Identifier);
        Assert.Equal(None, new ScheduleParticipant(ScheduleParticipantKind.User, "not-a-guid").Identifier);
        Assert.Equal(None, new ScheduleParticipant(ScheduleParticipantKind.Email, RoleId.ToString()).Identifier);
        Assert.False((new string('a', ScheduleParticipant.MaxValueLength) + "@example.test").IsScheduleEmailAddress);
    }

    private static readonly Guid RoleId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Theory]
    [InlineData(ScheduleNotification.Never, false, false)]
    [InlineData(ScheduleNotification.Always, true, true)]
    [InlineData(ScheduleNotification.Success, true, false)]
    [InlineData(ScheduleNotification.Failure, false, true)]
    public void Wants_FollowsTheNotificationSetting(ScheduleNotification notify, bool onSuccess, bool onFailure)
    {
        Assert.Equal((onSuccess, onFailure), (notify.Wants(true), notify.Wants(false)));
    }

    [Fact]
    public void Keys_AreCamelCaseAndParseCaseInsensitively()
    {
        Assert.Equal("notRequested", ScheduleRunEmail.NotRequested.Key);
        Assert.Equal("succeeded", ScheduleRunStatus.Succeeded.Key);
        Assert.Equal(Some(ScheduleNotification.Failure), " FAILURE ".ToOption().ToScheduleNotification());
        Assert.Equal(Some(ScheduleParticipantKind.Email), "email".ToOption().ToScheduleParticipantKind());
        Assert.Equal(Some(ScheduleRunEmail.NoRecipients), "noRecipients".ToOption().ToScheduleRunEmail());
        Assert.True("unknown".ToOption().ToScheduleRunStatus().IsNone());
        Option<string> missing = None;
        Assert.True(missing.ToScheduleNotification().IsNone());
    }

    [Theory]
    [InlineData(ScheduleParticipantKind.Role, "11111111-1111-1111-1111-111111111111", true)]
    [InlineData(ScheduleParticipantKind.User, "00000000-0000-0000-0000-000000000000", false)]
    [InlineData(ScheduleParticipantKind.User, "nope", false)]
    [InlineData(ScheduleParticipantKind.Email, "ops@example.test", true)]
    [InlineData(ScheduleParticipantKind.Email, "Ops <ops@example.test>", false)]
    [InlineData(ScheduleParticipantKind.Email, "not-an-email", false)]
    [InlineData(ScheduleParticipantKind.Email, "", false)]
    public void Participant_IsValid_ChecksTheValueForTheKind(ScheduleParticipantKind kind, string value, bool valid)
    {
        Assert.Equal(valid, new ScheduleParticipant(kind, value).IsValid);
    }

    [Fact]
    public void Participants_NormalizeDeduplicateAndSplitByKind()
    {
        var participants = new ScheduleParticipants(
        [
            new(ScheduleParticipantKind.Role, RoleId.ToString("N")),
            new(ScheduleParticipantKind.Role, RoleId.ToString()),
            new(ScheduleParticipantKind.User, UserId.ToString().ToUpperInvariant()),
            new(ScheduleParticipantKind.Email, " ops@example.test "),
            new(ScheduleParticipantKind.Email, "OPS@example.test")
        ]).Normalized;

        Assert.Equal(3, participants.Items.Count);
        Assert.Equal([RoleId], participants.RoleIds);
        Assert.Equal([UserId], participants.UserIds);
        Assert.Equal(["ops@example.test"], participants.Emails);
        Assert.True(participants.IsValid);
        Assert.False(participants.IsEmpty);
        Assert.True(ScheduleParticipants.Empty.IsEmpty);
    }

    [Fact]
    public void Participants_JsonRoundTripsAndUsesValueEquality()
    {
        var participants = new ScheduleParticipants(
        [
            new(ScheduleParticipantKind.Role, RoleId.ToString()),
            new(ScheduleParticipantKind.Email, "ops@example.test")
        ]);

        var json = participants.ToJson();

        Assert.Contains("\"kind\":\"role\"", json);
        Assert.Equal(participants, ScheduleParticipantsExtensions.ParseScheduleParticipants(json.ToOption()));
        Assert.Equal(participants, JsonSerializer.Deserialize<ScheduleParticipants>(JsonSerializer.Serialize(participants)));
        Assert.Equal(ScheduleParticipants.Empty, ScheduleParticipantsExtensions.ParseScheduleParticipants(((string?)null).ToOption()));
        Assert.Throws<FormatException>(() => ScheduleParticipantsExtensions.ParseScheduleParticipants("[{\"kind\":\"robot\",\"value\":\"x\"}]".ToOption()));
    }

    [Fact]
    public void Participants_NullEntryIsAJsonError()
    {
        Assert.Throws<FormatException>(() => ScheduleParticipantsExtensions.ParseScheduleParticipants("[null]".ToOption()));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ScheduleParticipants>("[null]"));
    }

    [Fact]
    public void Parameters_EqualityComparesKeysOrdinallyRegardlessOfTheDictionaryComparer()
    {
        var ordinal = new ScheduleParameters(new Dictionary<string, string>(StringComparer.Ordinal) { ["Key"] = "1" });
        var ignoreCase = new ScheduleParameters(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["key"] = "1" });
        var matching = new ScheduleParameters(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Key"] = "1" });

        Assert.NotEqual(ordinal, ignoreCase);
        Assert.NotEqual(ignoreCase, ordinal);
        Assert.Equal(ordinal, matching);
        Assert.Equal(matching, ordinal);
        Assert.Equal(ordinal.GetHashCode(), matching.GetHashCode());
    }

    [Fact]
    public void Parameters_JsonIsSortedAndRoundTrips()
    {
        var parameters = new ScheduleParameters(new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" });

        Assert.Equal("{\"a\":\"1\",\"b\":\"2\"}", parameters.ToJson());
        Assert.Equal(parameters, ScheduleExtensions.ParseScheduleParameters(parameters.ToJson().ToOption()));
        Assert.Equal(parameters, new ScheduleParameters(new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" }));
        Assert.Equal(ScheduleParameters.Empty, ScheduleExtensions.ParseScheduleParameters("".ToOption()));
    }

    [Fact]
    public void NextRunAfter_IsNoneWhenDisabled()
    {
        var cron = Behind.Common.Scheduling.CronExpression.TryParse("0 * * * *").Match(() => throw new InvalidOperationException(), c => c);
        var moment = new DateTimeOffset(2026, 11, 16, 10, 30, 0, TimeSpan.Zero);
        var schedule = new Schedule("Hourly", cron, "test", ScheduleParameters.Empty, true, ScheduleNotification.Never);

        Assert.Equal(Some(moment.AddMinutes(30)), schedule.NextRunAfter(moment));
        Assert.True((schedule with { Enabled = false }).NextRunAfter(moment).IsNone());
    }

    [Fact]
    public void ScheduleTypeConverters_RoundTripParametersAndParticipants()
    {
        var parameters = new ScheduleParameters(new Dictionary<string, string> { ["key"] = "value" });
        var parameterConverter = new ScheduleParametersTypeConverter();
        Assert.True(parameterConverter.CanConvertFrom(null, typeof(string)));
        Assert.True(parameterConverter.CanConvertTo(null, typeof(string)));
        Assert.Equal(parameters, parameterConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, parameters.ToJson()));
        Assert.Equal(parameters.ToJson(), parameterConverter.ConvertTo(
            null, CultureInfo.InvariantCulture, parameters, typeof(string)));

        var participants = new ScheduleParticipants(
            [new ScheduleParticipant(ScheduleParticipantKind.Email, "ops@example.test")]);
        var participantConverter = new ScheduleParticipantsTypeConverter();
        Assert.True(participantConverter.CanConvertFrom(null, typeof(string)));
        Assert.True(participantConverter.CanConvertTo(null, typeof(string)));
        Assert.Equal(participants, participantConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, participants.ToJson()));
        Assert.Equal(participants.ToJson(), participantConverter.ConvertTo(
            null, CultureInfo.InvariantCulture, participants, typeof(string)));

        Assert.Throws<NotSupportedException>(() => parameterConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, 123));
        Assert.Throws<NotSupportedException>(() => participantConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, 123));
    }

    [Fact]
    public void ParametersTypeConverter_RejectsUnsupportedConversions()
    {
        var converter = new ScheduleParametersTypeConverter();

        Assert.False(converter.CanConvertFrom(null, typeof(int)));
        Assert.False(converter.CanConvertTo(null, typeof(int)));
        Assert.Throws<NotSupportedException>(() => converter.ConvertTo(
            null, CultureInfo.InvariantCulture, ScheduleParameters.Empty, typeof(int)));
        Assert.Equal("123", converter.ConvertTo(null, CultureInfo.InvariantCulture, 123, typeof(string)));
    }
}
