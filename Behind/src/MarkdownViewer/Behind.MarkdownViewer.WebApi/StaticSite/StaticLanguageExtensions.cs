using System.Globalization;
using Behind.Common;
using Behind.MarkdownViewer.Common;

namespace Behind.MarkdownViewer.WebApi.StaticSite;

public static class StaticLanguageExtensions
{
    extension(string code)
    {
        public string ToLanguageLabel() =>
            FunctionalExtensions.Try(() => CultureInfo.GetCultureInfo(code).NativeName).Run().Match(
                _ => code,
                name => string.IsNullOrWhiteSpace(name) ? code : name!);
    }

    extension(IEnumerable<StaticLibrary> libraries)
    {
        public IReadOnlyList<StaticLanguage> ToLanguages() =>
        [
            ..libraries
                .SelectMany(library => library.Workspace.LocaleCode
                    .AsEnumerable()
                    .Where(_ => library.Pages.Count > 0)
                    .Select(code => new StaticLanguage(
                        code,
                        code.ToLanguageLabel(),
                        library.Pages.Select(page => page.Path).ToHashSet(StringComparer.Ordinal)))
                )
        ];
    }
}
