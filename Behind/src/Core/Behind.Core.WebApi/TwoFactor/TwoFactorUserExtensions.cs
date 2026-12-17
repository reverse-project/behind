using Behind.Common;
using Behind.Core.Domain;
using Behind.Core.WebApi.Identity;

namespace Behind.Core.WebApi.TwoFactor;

public static class TwoFactorUserExtensions
{
    extension(ApplicationUser user)
    {
        public string Account => user.Emails.FirstOrDefault()?.Value ?? user.Id.ToString();

        public string FriendlyName => string.IsNullOrWhiteSpace(user.DisplayName) ? user.Account : user.DisplayName;
    }

    extension(Option<string> name)
    {
        public string ToPasskeyName() =>
            name.Map(value => value.Trim())
                .Where(value => value.Length > 0)
                .Map(value => value.Shortened(UserPasskey.MaxNameLength))
                .GetOrElse(TwoFactorEnrollment.DefaultPasskeyName);
    }
}
