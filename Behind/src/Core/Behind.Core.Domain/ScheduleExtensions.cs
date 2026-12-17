using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain;

public static class ScheduleExtensions
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private static readonly IReadOnlyDictionary<string, ScheduleNotification> Notifications =
        Enum.GetValues<ScheduleNotification>().ToDictionary(value => value.Key, value => value, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, ScheduleParticipantKind> ParticipantKinds =
        Enum.GetValues<ScheduleParticipantKind>().ToDictionary(value => value.Key, value => value, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, ScheduleRunStatus> RunStatuses =
        Enum.GetValues<ScheduleRunStatus>().ToDictionary(value => value.Key, value => value, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, ScheduleRunEmail> RunEmails =
        Enum.GetValues<ScheduleRunEmail>().ToDictionary(value => value.Key, value => value, StringComparer.OrdinalIgnoreCase);

    extension(ScheduleNotification notification)
    {
        public string Key => JsonNamingPolicy.CamelCase.ConvertName(notification.ToString());

        public bool Wants(bool succeeded) =>
            notification switch
            {
                ScheduleNotification.Always => true,
                ScheduleNotification.Success => succeeded,
                ScheduleNotification.Failure => !succeeded,
                _ => false
            };
    }

    extension(ScheduleParticipantKind kind)
    {
        public string Key => JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());
    }

    extension(ScheduleRunStatus status)
    {
        public string Key => JsonNamingPolicy.CamelCase.ConvertName(status.ToString());
    }

    extension(ScheduleRunEmail email)
    {
        public string Key => JsonNamingPolicy.CamelCase.ConvertName(email.ToString());
    }

    extension(Option<string> key)
    {
        public Option<ScheduleNotification> ToScheduleNotification() => Lookup(Notifications, key);

        public Option<ScheduleParticipantKind> ToScheduleParticipantKind() => Lookup(ParticipantKinds, key);

        public Option<ScheduleRunStatus> ToScheduleRunStatus() => Lookup(RunStatuses, key);

        public Option<ScheduleRunEmail> ToScheduleRunEmail() => Lookup(RunEmails, key);

    }

    extension(string address)
    {
        public bool IsScheduleEmailAddress =>
            !string.IsNullOrWhiteSpace(address)
            && address.Length <= ScheduleParticipant.MaxValueLength
            && MailAddress.TryCreate(address.Trim(), out var parsed)
            && string.Equals(parsed.Address, address.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    extension(ScheduleParticipant participant)
    {
        public bool IsValid =>
            participant.Kind switch
            {
                ScheduleParticipantKind.Role or ScheduleParticipantKind.User =>
                    Guid.TryParse(participant.Value, out var id) && id != Guid.Empty,
                ScheduleParticipantKind.Email => participant.Value.IsScheduleEmailAddress,
                _ => false
            };

        public Option<Guid> Identifier =>
            participant.Kind is not ScheduleParticipantKind.Email && Guid.TryParse(participant.Value, out var id)
                ? Some(id)
                : None;
    }

    extension(ScheduleParticipants participants)
    {
        public bool IsValid => participants.Items.All(participant => participant.IsValid);

        public bool IsEmpty => participants.Items.Count == 0;

        public IReadOnlyList<Guid> RoleIds => participants.IdsOf(ScheduleParticipantKind.Role);

        public IReadOnlyList<Guid> UserIds => participants.IdsOf(ScheduleParticipantKind.User);

        public IReadOnlyList<string> Emails =>
            participants.Items
                .Where(participant => participant.Kind == ScheduleParticipantKind.Email)
                .Select(participant => participant.Value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        public ScheduleParticipants Normalized =>
            new(participants.Items
                .Select(participant => participant with
                {
                    Value = participant.Kind == ScheduleParticipantKind.Email
                        ? participant.Value.Trim()
                        : Guid.TryParse(participant.Value, out var id) ? id.ToString() : participant.Value.Trim()
                })
                .DistinctBy(participant => (participant.Kind, participant.Value.ToUpperInvariant()))
                .ToList());

        public string ToJson() =>
            ValidatedJson("schedule-participants-1.0.0",
                participants.Items.Select(participant => new ParticipantJson(participant.Kind.Key, participant.Value)));

        private IReadOnlyList<Guid> IdsOf(ScheduleParticipantKind kind) =>
            participants.Items
                .Where(participant => participant.Kind == kind)
                .Bind(participant => participant.Identifier)
                .Distinct()
                .ToList();
    }

    extension(ScheduleParameters parameters)
    {
        public string ToJson() =>
            ValidatedJson("schedule-parameters-1.0.0",
                new SortedDictionary<string, string>(parameters.Values.ToDictionary(), StringComparer.Ordinal));
    }

    extension(Schedule schedule)
    {
        public Option<DateTimeOffset> NextRunAfter(DateTimeOffset moment) =>
            schedule.Enabled ? schedule.Cron.Next(moment) : None;
    }

    public static ScheduleParticipants ParseScheduleParticipants(Option<string> json) =>
        json.Match(
            () => ScheduleParticipants.Empty,
            value => string.IsNullOrWhiteSpace(value)
                ? ScheduleParticipants.Empty
                : new ScheduleParticipants(
                    ParseValidated<List<ParticipantJson?>>(value, "schedule-participants-1.0.0").GetOrElse([])
                    .Select(item => item ?? throw new FormatException("A participant entry is missing."))
                    .Select(item => item.Kind.ToOption().ToScheduleParticipantKind().Match(
                        () => throw new FormatException($"Unknown participant kind '{item.Kind}'."),
                        kind => new ScheduleParticipant(kind, item.Value ?? string.Empty)))
                    .ToList()));

    public static ScheduleParameters ParseScheduleParameters(Option<string> json) =>
        json.Match(
            () => ScheduleParameters.Empty,
            value => string.IsNullOrWhiteSpace(value)
                ? ScheduleParameters.Empty
                : new ScheduleParameters(
                    ParseValidated<Dictionary<string, string>>(value, "schedule-parameters-1.0.0")
                        .GetOrElse(new Dictionary<string, string>())));

    private static Option<T> ParseValidated<T>(string json, string schema)
    {
        var node = JsonNode.Parse(json);
        JsonSchemas.Validate(schema, node);
        var parsed = node.Deserialize<T>(SerializerOptions);
        return parsed is null ? None : Some(parsed);
    }

    private static string ValidatedJson<T>(string schema, T value)
    {
        var node = JsonSerializer.SerializeToNode(value, SerializerOptions);
        JsonSchemas.Validate(schema, node);
        return node!.ToJsonString();
    }

    private static Option<T> Lookup<T>(IReadOnlyDictionary<string, T> values, Option<string> key) =>
        key.Bind(text => values.TryGetValue(text.Trim(), out var value) ? Some(value) : None);

    private sealed record ParticipantJson(string Kind, string? Value);
}
