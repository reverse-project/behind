using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Core.Domain;

namespace Behind.Core.WebApi.Endpoints;

public static class UserSettingExtensions
{
    extension(string key)
    {
        public async Task<bool> AcceptsAsync(
            string value,
            LocaleCatalog locales,
            CancellationToken cancellationToken = default)
        {
            if (value == string.Empty)
            {
                return true;
            }

            return key switch
            {
                UserSettingKeys.Locale => await locales.ContainsAsync(value, cancellationToken),
                UserSettingKeys.FanSubReaderMode => value is "single" or "spread",
                _ => false
            };
        }
    }
}
