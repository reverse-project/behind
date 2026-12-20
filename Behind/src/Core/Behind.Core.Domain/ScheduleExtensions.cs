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

        public Option<ScheduleRunStatus> ToScheduleRunStatus() => Lookup(RunStatuses, key);

        public Option<ScheduleRunEmail> ToScheduleRunEmail() => Lookup(RunEmails, key);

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

}
