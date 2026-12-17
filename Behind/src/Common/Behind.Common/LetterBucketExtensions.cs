namespace Behind.Common;

public static class LetterBucketExtensions
{
    public const string Other = "#";

    public static readonly IReadOnlyList<string> All =
        [..Enumerable.Range('A', 26).Select(letter => ((char)letter).ToString()), Other];

    public static string Alphabet => string.Concat(All.Take(26));

    public static Option<string> ParseLetterBucket(Option<string> value)
    {
        var normalized = value.Map(text => text.Trim().ToUpperInvariant()).GetOrElse(string.Empty);

        return All.Find(bucket => bucket == normalized);
    }

    extension(Option<string> label)
    {
        public string ToLetterBucket()
        {
            var first = label.Map(text => text.FirstOrDefault().ToString().ToUpperInvariant()).GetOrElse(string.Empty);

            return Alphabet.Contains(first) && first.Length == 1 ? first : Other;
        }
    }
}
