using Behind.Common;

namespace Behind.Core.Domain;

public static class RouteTargetExtensions
{
    private const string RoutePrefix = "#/";

    extension(Option<string> target)
    {
        public bool IsValidRouteTarget =>
            target.Match(
                () => false,
                value => value.Length <= RouteAlias.MaxTargetLength
                         && value.Length > RoutePrefix.Length
                         && value.StartsWith(RoutePrefix, StringComparison.Ordinal)
                         && !value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character))
                         && !value.Contains('\\'));
    }
}
