using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.WebApi.Infrastructure.Localization;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Settings;

public static class SettingsLocaleExtensions
{
    public const string DefaultLocalePath = "Frontend:Site:DefaultLocale";

    extension(IReadOnlyList<LocaleInfo> locales)
    {
        public Option<IReadOnlyList<SettingsOption>> OptionsFor(string file, string path) =>
            IsDefaultLocale(file, path)
                ? Some<IReadOnlyList<SettingsOption>>(
                    [..locales.Select(locale => new SettingsOption(locale.Code, locale.Name))])
                : None;
    }

    extension(IReadOnlyDictionary<string, JsonNode?> planned)
    {
        public async Task<bool> HasKnownLocale(
            string file,
            LocaleCatalog locales,
            CancellationToken cancellationToken = default)
        {
            if (!IsDefaultLocale(file, DefaultLocalePath) || !planned.TryGetValue(DefaultLocalePath, out var node))
            {
                return true;
            }

            return node is JsonValue value
                && value.TryGetValue<string>(out var code)
                && await locales.ContainsAsync(code, cancellationToken);
        }
    }

    private static bool IsDefaultLocale(string file, string path) =>
        string.Equals(file, ConfigurationFileCatalog.FrontendFile, StringComparison.OrdinalIgnoreCase)
        && path == DefaultLocalePath;
}
