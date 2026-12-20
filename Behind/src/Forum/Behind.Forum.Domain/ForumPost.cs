using System.Text.Json.Serialization;
using Behind.Common;

namespace Behind.Forum.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<PublicationState>))]
public enum PublicationState
{
    Published,
    Pending,
    Rejected
}

public sealed record ForumPost(
    string Title,
    string Body,
    PublicationState State,
    bool IsAnonymous = false)
{
    public ForumBoard Board { get; init; } = null!;
    public Option<ForumPost> Topic { get; init; }
}
