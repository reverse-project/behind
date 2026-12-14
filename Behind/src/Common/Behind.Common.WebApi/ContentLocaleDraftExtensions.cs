using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi.Infrastructure.Localization;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.WebApi;

public static class ContentLocaleDraftExtensions
{
    extension(ContentLocaleDraft draft)
    {
        public async Task<bool> SelectContentLocale(
            Option<IContentLocaleStore> context, Option<LocaleCatalog> locales, CancellationToken cancellationToken)
        {
            if (!draft.ContentLocaleSpecified || context.IsNone() || locales.IsNone())
            {
                return true;
            }

            var contextValue = context.Match(() => throw new InvalidOperationException(), value => value);
            var localesValue = locales.Match(() => throw new InvalidOperationException(), value => value);
            var requestedLocale = draft.ContentLocale.ToOption();
            var locale = await localesValue.NormalizeContentLocale(requestedLocale, cancellationToken);
            if (requestedLocale.Match(() => false, _ => true) && locale.IsNone())
            {
                return false;
            }
            contextValue.ContentLocaleSpecified = true;
            contextValue.SelectedContentLocale = locale;
            return true;
        }
    }

    extension(LocaleCatalog locales)
    {
        public Task<Option<string>> NormalizeContentLocale(Option<string> locale, CancellationToken cancellationToken) =>
            locale.Match(
                () => Task.FromResult<Option<string>>(None),
                async value => (await locales.ListAsync(cancellationToken))
                    .Select(item => item.Code)
                    .FirstOrDefault(code => string.Equals(code, value, StringComparison.OrdinalIgnoreCase)).ToOption());
    }
}
