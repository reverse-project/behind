namespace Behind.Accounting.Domain;

public sealed record CurrencyCode
{
    public string Value { get; }

    public CurrencyCode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var trimmed = value.Trim();
        if (trimmed.Length != 3 || trimmed.Any(character =>
                character is not (>= 'A' and <= 'Z') and not (>= 'a' and <= 'z')))
        {
            throw new ArgumentException("A currency code must consist of three ASCII letters.", nameof(value));
        }

        Value = trimmed.ToUpperInvariant();
    }

    public override string ToString() => Value;
}
