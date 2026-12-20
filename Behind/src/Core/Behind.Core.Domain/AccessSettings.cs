using Behind.Common;

namespace Behind.Core.Domain;

public sealed record AccessSettings(
    bool RestrictionEnabled,
    string RestrictedToRole,
    string RestrictionMessage,
    bool ModeratedSignUp,
    string RestrictionTitle = "")
{
    public const string EntityType = nameof(AccessSettings);
    public const int MaxRoleLength = 100;
    public const int MaxTitleLength = 200;
    public const int MaxMessageLength = 20_000;

    public static AccessSettings Open { get; } = new(false, DomainConstants.UsersRole, string.Empty, false);
}
