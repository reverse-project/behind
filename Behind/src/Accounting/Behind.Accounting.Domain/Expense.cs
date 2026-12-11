using Behind.Common;

namespace Behind.Accounting.Domain;

public sealed record Expense
{
    public VersionedKey<Guid> Id { get; }

    public Guid FamilySpaceId { get; }

    public Guid CategoryId { get; }

    public Guid CreatedById { get; }

    public long AmountMinorUnits { get; }

    public CurrencyCode Currency { get; }

    public DateOnly Date { get; }

    [Sensible]
    public string Description { get; }

    internal Expense(
        VersionedKey<Guid> id,
        Guid familySpaceId,
        Guid categoryId,
        Guid createdById,
        long amountMinorUnits,
        CurrencyCode currency,
        DateOnly date,
        string description)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(currency);

        if (familySpaceId == Guid.Empty)
        {
            throw new ArgumentException("A family space is required.", nameof(familySpaceId));
        }

        if (categoryId == Guid.Empty)
        {
            throw new ArgumentException("A category is required.", nameof(categoryId));
        }

        if (createdById == Guid.Empty)
        {
            throw new ArgumentException("A creator is required.", nameof(createdById));
        }

        if (amountMinorUnits <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinorUnits), "An expense amount must be positive.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        Id = id;
        FamilySpaceId = familySpaceId;
        CategoryId = categoryId;
        CreatedById = createdById;
        AmountMinorUnits = amountMinorUnits;
        Currency = currency;
        Date = date;
        Description = description.Trim();
    }

    internal Expense With(
        long version,
        Guid categoryId,
        long amountMinorUnits,
        CurrencyCode currency,
        DateOnly date,
        string description) =>
        new(
            new VersionedKey<Guid>(Id.Key, version),
            FamilySpaceId,
            categoryId,
            CreatedById,
            amountMinorUnits,
            currency,
            date,
            description);
}
