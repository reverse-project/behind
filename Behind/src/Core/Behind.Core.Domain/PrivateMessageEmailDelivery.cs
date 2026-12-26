using Behind.Common;

namespace Behind.Core.Domain;

public sealed record PrivateMessageEmailDelivery(
    [property: Sensible] string Email,
    string Status,
    int Attempts);
