using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.WebApi;
using Behind.Core.WebApi.Scheduling;
using Behind.FanSub.WebApi;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.FileProviders;

namespace Behind.Tests.CoreWebApi;

public partial class LocalizationCompletenessTests
{
    private static readonly IFileProvider Provider = EmbeddedFrontend.CreateFileProvider();
    private static readonly ModuleCatalog FanSubCatalog =
        ModuleCatalog.Create([FanSubModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
    private static readonly IFileProvider FanSubProvider = EmbeddedFrontend.CreateFileProvider(null, FanSubCatalog);

    private static readonly string[] SourceExtensions = [".js", ".html"];

    private static readonly string[] LibraryFolders = ["libraries"];

    private static readonly string[] TechnicalSuffixes = ["json", "js", "html", "css", "txt", "png", "svg"];

    private static readonly string[] NotificationTitleKeys =
    [
        "notifications.contactRequest",
        "notifications.forumModeration",
        "notifications.forumReview",
        "notifications.privateMessage",
        "notifications.registrationApproval",
        "notifications.registrationApproved",
        "notifications.report",
        "notifications.scheduleRun"
    ];

    [GeneratedRegex(@"[""']((?:[a-z][A-Za-z0-9]*)(?:\.[A-Za-z0-9]+)+)[""']")]
    private static partial Regex QuotedKeyPattern();

    [GeneratedRegex(@"(?:\b(?:t|text)\s*\(\s*|\bt\s*:\s*)[""']((?:[a-z][A-Za-z0-9]*)(?:\.[A-Za-z0-9]+)+)[""']")]
    private static partial Regex TranslationKeyPattern();

    [GeneratedRegex(@"<(?<tag>[a-zA-Z][a-zA-Z0-9-]*)(?<attributes>(?:[^<>""']|""[^""]*""|'[^']*')*)>(?<text>[^<>]+)")]
    private static partial Regex TextNodePattern();

    private static IEnumerable<string> SourceFiles(string folder = "/")
    {
        foreach (var entry in Provider.GetDirectoryContents(folder))
        {
            var path = folder == "/" ? entry.Name : $"{folder}/{entry.Name}";

            if (entry.IsDirectory)
            {
                if (!LibraryFolders.Contains(entry.Name))
                {
                    foreach (var nested in SourceFiles(path))
                    {
                        yield return nested;
                    }
                }
            }
            else if (SourceExtensions.Contains(Path.GetExtension(entry.Name)))
            {
                yield return path;
            }
        }
    }

    private static string Read(IFileProvider provider, string path)
    {
        using var reader = new StreamReader(provider.GetFileInfo(path).CreateReadStream(), Encoding.UTF8);

        return reader.ReadToEnd();
    }

    private static string Read(string path) => Read(Provider, path);

    private static IReadOnlyDictionary<string, string> ReadMessages(IFileProvider provider, string path)
    {
        using var document = JsonDocument.Parse(Read(provider, path));

        return document.RootElement.GetProperty("messages")
            .EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.GetString()!);
    }

    private static IReadOnlyDictionary<string, string> Messages(string locale) =>
        ReadMessages(Provider, $"locales/{locale}.json");

    private static IReadOnlyDictionary<string, string> CoreAndFanSubNewsMessages(string locale)
    {
        var messages = ReadMessages(FanSubProvider, $"modules/fansub/locales/{locale}.json")
            .Where(pair => pair.Key.StartsWith("news.", StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        foreach (var (key, value) in Messages(locale))
        {
            messages[key] = value;
        }

        return messages;
    }

    private static IEnumerable<string> KeyLikeLiterals(
        string source, IReadOnlySet<string> prefixes, IReadOnlySet<string> knownKeys) =>
        QuotedKeyPattern().Matches(source)
            .Select(match => match.Groups[1].Value)
            .Where(literal => knownKeys.Contains(literal) || !TechnicalSuffixes.Contains(literal.Split('.')[^1]))
            .Concat(TranslationKeyPattern().Matches(source).Select(match => match.Groups[1].Value))
            .Where(literal => prefixes.Contains(literal.Split('.')[0]))
            .Distinct();

    [Fact]
    public void EveryKeyUsedInTheFrontend_IsDefinedInTheInternationalEnglishLocale()
    {
        var messages = CoreAndFanSubNewsMessages("en-US");
        var prefixes = messages.Keys.Select(key => key.Split('.')[0]).ToHashSet();
        var knownKeys = messages.Keys.ToHashSet();

        var missing = SourceFiles()
            .SelectMany(path => KeyLikeLiterals(Read(path), prefixes, knownKeys).Select(key => $"{path}: {key}"))
            .Where(entry => !messages.ContainsKey(entry[(entry.IndexOf(": ", StringComparison.Ordinal) + 2)..]))
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryKeyOfTheInternationalEnglishLocale_IsUsedByTheFrontend()
    {
        var english = Messages("en-US");
        var messages = CoreAndFanSubNewsMessages("en-US");
        var prefixes = messages.Keys.Select(key => key.Split('.')[0]).ToHashSet();
        var knownKeys = messages.Keys.ToHashSet();

        var sources = SourceFiles()
            .Select(path => Read(path))
            .ToArray();
        var used = sources
            .SelectMany(source => KeyLikeLiterals(source, prefixes, knownKeys))
            .ToHashSet();
        used.UnionWith(CoreModule.Descriptor.Widgets.Select(widget => widget.Name));
        var schedulerOptions = Substitute.For<IOptionsMonitor<SchedulerConfiguration>>();
        schedulerOptions.CurrentValue.Returns(new SchedulerConfiguration());
        var scheduledAction = new SessionCleanupScheduledAction(Substitute.For<ISessionCommands>(), schedulerOptions).Descriptor;
        used.Add(scheduledAction.NameKey);
        used.UnionWith(scheduledAction.Parameters.Select(parameter => parameter.LabelKey));
        used.Add(VfsCleanupScheduledAction.ActionDescriptor.NameKey);
        used.Add(DatabaseMigratorScheduledAction.ActionDescriptor.NameKey);
        used.Add("app.skipToContent");
        if (sources.Any(source => source.Contains("$parent.t(titleKey)", StringComparison.Ordinal)))
        {
            Assert.All(NotificationTitleKeys, key => Assert.Contains(key, english.Keys));
            used.UnionWith(NotificationTitleKeys);
        }
        if (sources.Any(source => source.Contains("\"subaccount.profileType.\" + type", StringComparison.Ordinal)))
        {
            var profileTypeKeys = new[] { "subaccount.profileType.adult", "subaccount.profileType.child" };
            Assert.All(profileTypeKeys, key => Assert.Contains(key, english.Keys));
            used.UnionWith(profileTypeKeys);
        }
        if (sources.Any(source => source.Contains("\"audit.entities.\" + name", StringComparison.Ordinal)))
        {
            used.UnionWith(english.Keys.Where(key => key.StartsWith("audit.entities.", StringComparison.Ordinal)));
        }
        if (sources.Any(source => source.Contains("\"audit.sort.\" + name", StringComparison.Ordinal)))
        {
            used.UnionWith(english.Keys.Where(key => key.StartsWith("audit.sort.", StringComparison.Ordinal)));
        }

        var unused = english.Keys.Where(key => !used.Contains(key)).Order().ToList();

        Assert.True(unused.Count == 0, string.Join(", ", unused));
    }

    [Fact]
    public void KeyLikeLiterals_IncludesTranslationKeysWithTechnicalSuffixesButExcludesFiles()
    {
        var literals = KeyLikeLiterals(
            """'settings.structured.json' 'settings.schema.json' 'settings.missing' t('settings.missing.json')""",
            new HashSet<string> { "settings" },
            new HashSet<string> { "settings.structured.json" });

        Assert.Equal(new[] { "settings.structured.json", "settings.missing", "settings.missing.json" }, literals);
    }

    [Fact]
    public void Hungarian_HasExactlyTheKeysOfTheInternationalEnglishLocale()
    {
        Assert.Equal(CoreAndFanSubNewsMessages("en-US").Keys.Order(), CoreAndFanSubNewsMessages("hu-HU").Keys.Order());
    }

    [Fact]
    public void Hungarian_KeepsThePlaceholdersOfTheInternationalEnglishLocale()
    {
        var english = CoreAndFanSubNewsMessages("en-US");

        var differing = CoreAndFanSubNewsMessages("hu-HU")
            .Where(pair => !Placeholders(english[pair.Key]).SequenceEqual(Placeholders(pair.Value)))
            .Select(pair => pair.Key)
            .ToList();

        Assert.Empty(differing);
    }

    [Fact]
    public void Views_HaveNoTextThatIsNotLocalized()
    {
        var offenders = SourceFiles()
            .Where(path => path.EndsWith(".html", StringComparison.Ordinal) && path != "index.html")
            .SelectMany(path => UnlocalizedTexts(Read(path)).Select(text => $"{path}: {text}"))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("""<button data-bind="enable: count() > 1, t: 'common.remove'">Remove</button>""")]
    [InlineData("""<button data-bind="enable: count() < 2, t: 'common.remove'">Remove</button>""")]
    [InlineData("""<p title="A > B" data-bind="text: message">Message</p>""")]
    [InlineData("""<label title='A < B' data-bind="t: 'common.name'">Name</label>""")]
    public void LocalizedText_WithAngleBracketsInQuotedAttributes_IsNotFlagged(string html)
    {
        Assert.Empty(UnlocalizedTexts(html));
    }

    [Theory]
    [InlineData("""<button data-bind="enable: count() > 1">Remove</button>""", "Remove")]
    [InlineData("""<p title="A < B">Untranslated text</p>""", "Untranslated text")]
    [InlineData("""<button data-bind="enable: count() > 1, t: 'common.remove'">Remove</button><p>Untranslated text</p>""", "Untranslated text")]
    public void UnlocalizedText_WithAngleBracketsInQuotedAttributes_IsStillFlagged(string html, string expected)
    {
        Assert.Equal(expected, Assert.Single(UnlocalizedTexts(html)));
    }

    private static IEnumerable<string> Placeholders(string text) =>
        Regex.Matches(text, @"\{\d+\}").Select(match => match.Value).Order();

    private static IEnumerable<string> UnlocalizedTexts(string html) =>
        TextNodePattern().Matches(html)
            .Where(match => match.Groups["tag"].Value is not ("script" or "style" or "option" or "textarea" or "code"))
            .Where(match => HasLetters(match.Groups["text"].Value))
            .Where(match => !IsBound(match.Groups["attributes"].Value))
            .Select(match => match.Groups["text"].Value.Trim());

    private static bool HasLetters(string text) =>
        Regex.IsMatch(Regex.Replace(text, @"&[a-z]+;|\{\{.*?\}\}", string.Empty), @"[A-Za-z]{2,}");

    private static bool IsBound(string attributes) =>
        Regex.IsMatch(attributes, @"data-bind=""[^""]*\b(t|text|html|value|textInput):");
}
