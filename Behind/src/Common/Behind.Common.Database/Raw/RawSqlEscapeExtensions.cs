namespace Behind.Common.Database.Raw;

internal static class RawSqlEscapeExtensions
{
    extension(string term)
    {
        public string EscapeLike() =>
            term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
    }
}
