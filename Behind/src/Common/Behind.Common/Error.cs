using static Behind.Common.FunctionalExtensions;

namespace Behind.Common;

public static partial class FunctionalExtensions
{
    public static Error Error(string message) => new Error(message);
}

public class Error
{
    public virtual Option<string> Message { get; }
    public override string ToString() => Message.GetOrElse(string.Empty);
    protected Error() { Message = None; }
    internal Error(string message) { Message = Some(message); }

    public static implicit operator Error(string m) => new(m);
}