namespace Behind.Sport.Domain.BusinessLogicAdapters;

public interface IDraft<TDraft>
    where TDraft : IDraft<TDraft>
{
    TDraft Normalized();
}
