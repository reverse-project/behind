using Behind.Common;
using Behind.Quotes.Database;
using Behind.Quotes.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Quotes.WebApi.Endpoints;

public static class QuoteDraftExtensions
{
    extension(SaveQuoteRequest request)
    {
        public Option<QuoteDraft> ToDraft()
        {
            var text = (request.Text ?? string.Empty).Trim();
            var author = (request.Author ?? string.Empty).Trim();

            return text.Length == 0 || author.Length == 0 || text.Length > Quote.MaxTextLength || author.Length > Quote.MaxAuthorLength
                ? None
                : Some(new QuoteDraft(text, author));
        }
    }
}
